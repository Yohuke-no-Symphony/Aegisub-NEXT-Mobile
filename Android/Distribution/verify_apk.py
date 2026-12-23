"""Validate Android ELF inputs, the QNN runtime and the bundled offline model."""
import hashlib
import json
import os
from pathlib import Path
import re
import sys
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Shared/Distribution"))
from speech_ort import BOUND_SHA256, SHERPA
from android_native import digest_stream, verify_arm64_library, verify_qnn_library


def verify_library(archive, name):
    with archive.open(name) as stream:
        verify_arm64_library(stream, name)


def verify_qnn_inputs(archive, native, expected_manifest):
    if archive.read("assets/Qnn/manifest.json") != expected_manifest:
        raise ValueError("APK QNN 清单与已校验的原生输入不符。")
    inputs = json.loads(expected_manifest)
    if inputs.get("schemaVersion") != 1:
        raise ValueError("APK QNN 原生输入清单版本不受支持。")
    libraries = inputs["libraries"]
    assets = [name for name in archive.namelist() if name.startswith("assets/Qnn/") and not name.endswith("/")]
    expected_assets = {"assets/Qnn/manifest.json"} | {"assets/Qnn/Notices/" + name for name in inputs["notices"]}
    if len(assets) != len(expected_assets) or set(assets) != expected_assets:
        raise ValueError("APK QNN 许可证及清单列表与固定输入不一致。")
    actual = {Path(name).name for name in native
              if Path(name).name.startswith("libQnn") or Path(name).name == "libonnxruntime_providers_qnn.so"}
    if actual != set(libraries):
        raise ValueError("APK QNN 原生库列表与固定清单不一致。")
    for name, record in libraries.items():
        with archive.open("lib/arm64-v8a/" + name) as stream:
            verify_qnn_library(stream, name, record["architecture"])
            stream.seek(0)
            if digest_stream(stream) != record["sha256"]:
                raise ValueError(f"APK QNN 原生资源摘要错误：{name}")
    for name, record in inputs["notices"].items():
        with archive.open("assets/Qnn/Notices/" + name) as stream:
            if digest_stream(stream) != record["sha256"]:
                raise ValueError(f"APK QNN 许可证摘要错误：{name}")
    return {"lib/arm64-v8a/" + name for name in libraries}


def verify_koumori_variant(archive, base, expected_manifest):
    root = "assets/Koumori/Variants/"
    prefix = root + "qnn/"
    entries = [name for name in archive.namelist() if name.startswith(root) and not name.endswith("/")]
    if not entries and expected_manifest is None:
        return
    if expected_manifest is None or prefix + "variant.json" not in entries:
        raise ValueError("APK QNN encoder 派生包与本次构建输入不一致。")
    content = archive.read(prefix + "variant.json")
    if content != expected_manifest:
        raise ValueError("APK QNN encoder 派生包清单与已校验的离线输入不符。")
    manifest = json.loads(content)
    if manifest.get("schemaVersion") != 1 or manifest.get("backend") != "qnn" or \
            manifest.get("baseModelId") != base["modelId"] or manifest.get("baseEncoderSha256") != base["encoderSha256"]:
        raise ValueError("APK QNN encoder 派生包与基础模型或后端不匹配。")
    status = manifest.get("validationStatus")
    if status != "passed" and (status != "candidate" or os.environ.get("AEGINEXT_KOUMORI_TEST_VARIANTS") != "1"):
        raise ValueError("APK 包含未经质量验收的 QNN encoder 派生包。")
    filename = manifest.get("encoderFile")
    if not isinstance(filename, str) or not re.fullmatch(r"[A-Za-z0-9._-]+\.onnx", filename):
        raise ValueError("APK QNN encoder 派生包文件名无效。")
    if len(entries) != 2 or set(entries) != {prefix + "variant.json", prefix + filename}:
        raise ValueError("APK QNN encoder 派生包文件列表与固定清单不一致。")
    with archive.open(prefix + filename) as stream:
        if digest_stream(stream) != manifest.get("encoderSha256"):
            raise ValueError("APK QNN encoder 派生包摘要错误。")


def verify_apk(path, expected_manifest, expected_avc, expected_license, expected_ort, expected_qnn_manifest=None,
               expected_variant_manifest=None):
    with zipfile.ZipFile(path) as archive:
        native_entries = [name for name in archive.namelist() if name.startswith("lib/") and name.endswith(".so")]
        native = set(native_entries)
        required = {"libSkiaSharp.so", "libHarfBuzzSharp.so", "libonnxruntime.so", "libaeginext_avc.so",
                    "libaeginext_speech.so", "libsherpa-onnx-c-api.so"}
        if len(native_entries) != len(native) or any(len(name.split("/")) != 3 for name in native) or \
                {name.split("/")[1] for name in native} != {"arm64-v8a"} or not required <= {name.split("/")[-1] for name in native}:
            raise ValueError("APK 必须仅含 arm64-v8a，且包含 Skia、HarfBuzz、ONNX Runtime、语音分析库和备用 AVC 编码器。")
        qnn_libraries = verify_qnn_inputs(archive, native, expected_qnn_manifest) if expected_qnn_manifest is not None else set()
        for name in native - qnn_libraries:
            verify_library(archive, name)
        with archive.open("lib/arm64-v8a/" + SHERPA) as stream:
            if digest_stream(stream) != BOUND_SHA256:
                raise ValueError("APK 中的 sherpa-onnx 未正确绑定应用的 ONNX Runtime。")
        with archive.open("lib/arm64-v8a/libonnxruntime.so") as stream:
            if digest_stream(stream) != expected_ort:
                raise ValueError("APK 中的 ONNX Runtime 与 Android AAR 中的 ARM64 库不一致。")
        with archive.open("lib/arm64-v8a/libaeginext_avc.so") as stream:
            if digest_stream(stream) != expected_avc:
                raise ValueError("APK 中的备用 AVC 编码器与本次本地构建不一致。")
        if archive.read("assets/Notices/OpenH264-LICENSE.txt") != expected_license:
            raise ValueError("OpenH264 许可与构建源码不一致。")
        for notice in (Path(__file__).resolve().parents[2] / "Shared/Distribution/Speech/Notices").glob("*.txt"):
            if archive.read("assets/Notices/" + notice.name) != notice.read_bytes():
                raise ValueError(f"语音分析许可与构建源码不一致 {notice.name}")
        model = "assets/Koumori/"
        manifest = archive.read(model + "manifest.json")
        if hashlib.sha256(manifest).hexdigest() != expected_manifest:
            raise ValueError("APK 模型清单与已校验的离线输入不符。")
        data = json.loads(manifest)
        for part in ["model", "snapModel", "encoder", "frontend", "encoderFrontend", "decoder", "encoderLicense"]:
            filename = data[part + "File"]
            with archive.open(model + filename) as stream:
                if digest_stream(stream) != data[part + "Sha256"]:
                    raise ValueError(f"APK 内的离线资源摘要错误：{filename}")
        verify_koumori_variant(archive, data, expected_variant_manifest)
        for name in ["ONNXRuntime-LICENSE.txt", "ONNXRuntime-ThirdPartyNotices.txt"]:
            if not archive.getinfo("assets/KoumoriNotices/" + name).file_size:
                raise ValueError(f"APK 缺少许可声明：{name}")
