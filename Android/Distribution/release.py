"""Build, sign and verify an AegiNext Android Release APK."""
import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from contextlib import contextmanager
from pathlib import Path

ANDROID = Path(__file__).resolve().parents[1]
ROOT = ANDROID.parent
sys.path.insert(0, str(ROOT / "Shared/Distribution"))
from release_cli import ReleaseError, add_common_args, can_prompt, main_entry, menu, output, prompt, release_version, validate_version_args, run
from signing import credentials, default_password
from verify_apk import digest_stream, verify_apk

PROJECT = ANDROID / "AegiNext.Mobile.Android.csproj"


def dotnet_host():
    candidates = []
    if os.getenv("DOTNET_ROOT"):
        candidates.append(Path(os.environ["DOTNET_ROOT"]) / "dotnet")
    if shutil.which("dotnet"):
        candidates.append(Path(shutil.which("dotnet")).resolve())
    candidates.append(Path.home() / ".dotnet/dotnet")
    version = json.loads((ROOT / "global.json").read_text())["sdk"]["version"]
    major, minor, patch = version.split(".")
    band = f"{major}.{minor}.{int(patch) // 100 * 100:03d}"
    for candidate in candidates:
        installed = candidate.parent / "metadata/workloads" / band / "InstalledWorkloads"
        if candidate.is_file() and ((installed / "android").is_file() or (installed / "maui").is_file()):
            return candidate
    raise ReleaseError("找不到安装有 Android workload 的 dotnet，可用 DOTNET_ROOT 指定 SDK。")


def android_tools():
    sdk = Path(os.getenv("ANDROID_HOME") or os.getenv("ANDROID_SDK_ROOT") or Path.home() / "Library/Android/sdk")
    folders = [d for d in (sdk / "build-tools").glob("*") if re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", d.name)]
    for directory in sorted(folders, key=lambda d: tuple(map(int, d.name.split("."))), reverse=True):
        if all((directory / name).is_file() for name in ["aapt", "aapt2", "apksigner", "zipalign"]):
            return sdk, directory
    raise ReleaseError("找不到 Android SDK Build Tools，可用 ANDROID_HOME 指定 SDK。")


def device_list(adb):
    lines = output([adb, "devices", "-l"]).splitlines()
    rows = [line.split() for line in lines[1:]]
    return [(row[0], " ".join(row)) for row in rows if len(row) > 1 and row[1] == "device"]


def msbuild(value):
    return "".join(f"%{ord(c):02X}" if c in "%$@;'()*?," else c for c in str(value))


@contextmanager
def publication_lock(path):
    try:
        path.mkdir()
    except FileExistsError as error:
        raise ReleaseError("另一发布进程正在构建，请待其结束后重试。") from error
    try:
        yield
    finally:
        path.rmdir()


def main():
    parser = argparse.ArgumentParser(prog="release-android.sh", description="离线字幕工作台 ARM64 Release APK 自签名打包")
    add_common_args(parser)
    parser.add_argument("--keystore", type=Path, help="使用已有的发布密钥库")
    parser.add_argument("--create-keystore", nargs="?", const="", metavar="PATH", help="显式新建发布密钥库；可省略路径使用项目专用默认位置")
    parser.add_argument("--alias", "--key-alias", dest="alias", help="签名密钥别名")
    parser.add_argument("--store-pass", "--store-password-ref", dest="store_pass", help="keychain:服务名、env:变量或 file:文件")
    parser.add_argument("--key-pass", "--key-password-ref", dest="key_pass", help="别名密码引用，默认同密钥库")
    parser.add_argument("--install", action="store_true", help="验签成功后安装至指定设备")
    parser.add_argument("--device", help="adb 设备序列号")
    parser.add_argument("--list-devices", action="store_true")
    args = parser.parse_args()
    validate_version_args(args)
    interactive = can_prompt(args)
    sdk, build_tools = android_tools()
    adb = sdk / "platform-tools/adb"
    if args.list_devices:
        for _, row in device_list(adb):
            print(row)
        return
    properties = ET.parse(PROJECT).getroot()
    bundle_id = properties.findtext(".//ApplicationId")
    min_api = properties.findtext(".//SupportedOSPlatformVersion")
    default_path = Path.home() / "Library/Application Support/AegiNext/Signing/android-release.jks"
    create = args.create_keystore is not None
    if not interactive:
        missing = []
        if not args.version: missing.append("--version")
        if not args.build: missing.append("--build")
        if not create and not args.keystore: missing.append("--keystore PATH 或 --create-keystore [PATH]")
        if args.install and not args.device: missing.append("--device")
        if args.keystore and not create and not args.store_pass and args.keystore.expanduser().is_file():
            path = args.keystore.expanduser().resolve()
            args.cached_store_password = default_password(path, args.alias, "org.aeginext.mobile.android.release", False)
            if not args.cached_store_password: missing.append("--store-pass env:变量 或 file:路径")
        if missing:
            raise ReleaseError("缺少参数：" + "、".join(missing))
    release_version(args, ANDROID, interactive, properties.findtext(".//ApplicationDisplayVersion"))
    if int(args.build) > 2100000000:
        raise ReleaseError("Android 构建号须不大于 2100000000。")
    if args.device and not args.install:
        raise ReleaseError("--device 需要和 --install 一起使用。")
    if args.install and not args.device:
        args.device = menu("目标设备", device_list(adb))

    if create and args.keystore and args.create_keystore:
        raise ReleaseError("新建密钥库只能指定一处路径。")
    if not args.keystore and not create:
        if not interactive:
            raise ReleaseError("请选择 --keystore PATH 或 --create-keystore [PATH]。")
        choice = menu("签名密钥", [("project", f"使用 AegiNext 专用密钥（{default_path}）"),
                                  ("existing", "输入已有 keystore 路径"),
                                  ("create", f"首次创建项目专用密钥（{default_path}）")],
                      0 if default_path.exists() else 2)
        create = choice == "create"
        args.keystore = default_path if choice == "project" else Path(prompt("密钥库路径", str(default_path) if create else None))
    path = Path(args.create_keystore or args.keystore or default_path).expanduser()
    if path.is_symlink() and create:
        raise ReleaseError("新建密钥库不能覆盖符号链接。")
    path = path.resolve()
    if create and (ROOT == path or ROOT in path.parents):
        raise ReleaseError("请使用仓库外的签名密钥库。")
    if create and path.exists():
        raise ReleaseError("目标密钥库已存在，请使用 --keystore 复用。")
    if not create and not path.is_file():
        raise ReleaseError(f"未找到发布密钥库：{path}")
    if create and not args.alias:
        args.alias = prompt("新签名密钥别名", "aeginext") if interactive else "aeginext"
    if args.alias is not None and not args.alias.strip():
        raise ReleaseError("签名密钥别名不能为空。")

    dotnet = dotnet_host()
    expected_sdk = json.loads((ROOT / "global.json").read_text())["sdk"]["version"]
    if output([dotnet, "--version"], cwd=ROOT) != expected_sdk:
        raise ReleaseError(f"需使用仓库锁定的 .NET SDK {expected_sdk}。")
    keytool = str(Path(os.environ["JAVA_HOME"]) / "bin/keytool") if os.getenv("JAVA_HOME") else "keytool"
    version_dir = ANDROID / "Artifacts" / args.version
    version_dir.mkdir(parents=True, exist_ok=True)
    final = version_dir / args.build
    with publication_lock(version_dir.parent / ".release.lock"), tempfile.TemporaryDirectory(dir=version_dir, prefix=".release-") as temporary:
        if final.exists() or final.is_symlink():
            raise ReleaseError(f"产物已存在：{final}")
        stage = Path(temporary)
        # All restore and compile processes must use the same SDK host.
        build_env = dict(os.environ, DOTNET_ROOT=str(dotnet.parent), ANDROID_HOME=str(sdk), MSBUILDDISABLENODEREUSE="1")
        build_env["PATH"] = str(dotnet.parent) + os.pathsep + build_env["PATH"]
        inputs = ANDROID / "build/inputs"
        store_secret, key_secret = credentials(args, path, create, interactive, keytool)
        run([ROOT / "Shared/Distribution/prepare-android-inputs.sh", "--output", inputs], env=build_env, cwd=ROOT)
        sign_env = dict(build_env, AEGINEXT_STORE_SECRET=store_secret, AEGINEXT_KEY_SECRET=key_secret)
        certificate = run([keytool, "-exportcert", "-alias", args.alias, "-keystore", path,
                           "-storepass:env", "AEGINEXT_STORE_SECRET"], env=sign_env, stdout=subprocess.PIPE,
                          stdin=subprocess.DEVNULL).stdout
        fingerprint = hashlib.sha256(certificate).hexdigest()
        publish = stage / "publish"
        run([dotnet, "publish", PROJECT, "-c", "Release", "-r", "android-arm64", "--output", publish,
             "--disable-build-servers", "-p:AegiNextBuildRoot=" + msbuild(stage / "build"),
             "-p:CustomAfterDirectoryBuildProps=" + msbuild(ROOT / "Shared/Distribution/IsolatedCoreArtifacts.props"), "-p:AndroidPackageFormats=apk", "-p:AndroidKeyStore=true",
             "-p:AndroidSigningKeyStore=" + msbuild(path), "-p:AndroidSigningKeyAlias=" + msbuild(args.alias),
             "-p:AndroidSigningStorePass=env:AEGINEXT_STORE_SECRET", "-p:AndroidSigningKeyPass=env:AEGINEXT_KEY_SECRET",
             "-p:ApplicationDisplayVersion=" + args.version, "-p:ApplicationVersion=" + args.build,
             "-p:AegiNextAndroidInputs=" + msbuild(inputs), "-p:AegiNextSourceRoot=" + msbuild(inputs / "source")],
            cwd=ROOT, env=sign_env, stdin=subprocess.DEVNULL)
        signed = list(publish.glob("*-Signed.apk"))
        if len(signed) != 1:
            raise ReleaseError("Release 发布目录未产生唯一的已签名 APK。")
        apk = signed[0]
        report = output([build_tools / "apksigner", "verify", "--verbose", "--print-certs", apk])
        fingerprints = re.findall(r"^(?:Signer #\d+ |V[0-9.]+ Signer: )certificate SHA-256 digest:\s*([a-fA-F0-9]+)$", report, re.MULTILINE)
        if {f.lower() for f in fingerprints} != {fingerprint}:
            raise ReleaseError("APK 证书与所选密钥别名不一致。")
        run([build_tools / "zipalign", "-c", "-P", "16", "4", apk])
        manifest = output([build_tools / "aapt", "dump", "badging", apk])
        package = re.search(r"^package: name='([^']+)' versionCode='([^']+)' versionName='([^']+)'", manifest, re.MULTILINE)
        if not package or package.groups() != (bundle_id, args.build, args.version):
            raise ReleaseError("APK 标识或版本与请求不符。")
        if f"sdkVersion:'{min_api}'" not in manifest or "targetSdkVersion:'36'" not in manifest or "application-debuggable" in manifest:
            raise ReleaseError("APK 的最低 API、目标 API 或 Release 调试标志不符合约定。")
        tree = output([build_tools / "aapt2", "dump", "xmltree", apk, "--file", "AndroidManifest.xml"])
        services = re.findall(r"(?m)^\s*E: service [^\n]*\n((?:[ \t]+A:[^\n]*\n)+)", tree)
        export_service = next((item for item in services if f'"{bundle_id}.ExportService"' in item), "")
        flags = re.search(r":foregroundServiceType\([^)]*\)=0x([0-9a-fA-F]+)", export_service)
        if not flags or int(flags[1], 16) & 0x2001 != 0x2001:
            raise ReleaseError("APK 中的视频压制服务须同时声明 dataSync 和 mediaProcessing。")
        native_libraries = re.findall(r"(?m)^\s*E: uses-native-library [^\n]*\n((?:[ \t]+A:[^\n]*\n)+)", tree)
        cdsprpc = next((item for item in native_libraries if '"libcdsprpc.so"' in item), "")
        if not re.search(r":extractNativeLibs\([^)]*\)=true\b", tree) or not re.search(r":required\([^)]*\)=false\b", cdsprpc):
            raise ReleaseError("APK 须解包 QNN 原生库并将 FastRPC 系统库 libcdsprpc 声明为可选依赖。")
        model_hash = hashlib.sha256((inputs / "Koumori/manifest.json").read_bytes()).hexdigest()
        avc = json.loads((ANDROID / "build/openh264/build-info.json").read_text())
        license_text = (ANDROID / "Media/Native/Notices/OpenH264-LICENSE.txt").read_bytes()
        provenance = (inputs / "build-info.txt").read_text().rstrip()
        input_hashes = dict(line.split("=", 1) for line in provenance.splitlines())
        qnn_manifest = (inputs / "Qnn/manifest.json").read_bytes()
        if hashlib.sha256(qnn_manifest).hexdigest() != input_hashes["QNNManifestSHA256"]:
            raise ReleaseError("QNN 原生输入与本次构建记录不一致。")
        variant_path = inputs / "Koumori/Variants/qnn/variant.json"
        variant = variant_path.read_bytes() if variant_path.is_file() else None
        variant_digest = hashlib.sha256(variant).hexdigest() if variant is not None else ""
        if variant_digest != input_hashes.get("KoumoriVariantManifestSHA256", ""):
            raise ReleaseError("QNN encoder 派生包清单与本次构建记录不一致。")
        verify_apk(apk, model_hash, avc["librarySHA256"], license_text, input_hashes["ONNXRuntimeAndroidSHA256"], qnn_manifest, variant)
        delivery = stage / "delivery"
        delivery.mkdir()
        artifact = delivery / "AegiNextMobile.apk"
        apk.rename(artifact)
        with artifact.open("rb") as stream:
            checksum = digest_stream(stream)
        (delivery / "SHA256SUMS").write_text(f"{checksum}  {artifact.name}\n")
        mobile_commit = output(["git", "rev-parse", "HEAD"], cwd=ROOT)
        modified = output(["git", "status", "--porcelain", "--", "Android", "Shared", "release-android.sh", "global.json"], cwd=ROOT)
        (delivery / "build-info.txt").write_text(
            f"{provenance}\nMobileCommit={mobile_commit}\nMobileSourceStatus={'modified' if modified else 'clean'}\n"
            f"OpenH264={avc['version']}\nOpenH264Commit={avc['commit']}\nOpenH264LibrarySHA256={avc['librarySHA256']}\n"
            f"ApplicationId={bundle_id}\nVersion={args.version}\nBuild={args.build}\nABI=arm64-v8a\n"
            f"MinAPI={min_api}\nTargetAPI=36\nSigningKeyStore={path}\nSigningKeyAlias={args.alias}\nCertificateSHA256={fingerprint}\nAPK_SHA256={checksum}\n")
        delivery.rename(final)
    print(f"已签名并验证：{final / 'AegiNextMobile.apk'}\n证书 SHA-256：{fingerprint}", flush=True)
    if args.install:
        run([adb, "-s", args.device, "install", "-r", final / "AegiNextMobile.apk"])


if __name__ == "__main__":
    main_entry(main)
