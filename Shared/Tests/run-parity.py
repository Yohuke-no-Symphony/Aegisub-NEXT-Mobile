#!/usr/bin/env python3
"""Run paired AegiNext Mobile workbench scenarios on disposable simulators."""

import argparse
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
import hashlib
from html import escape
from itertools import product
import json
import math
import os
from pathlib import Path
import re
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
from threading import Event
import time
from uuid import uuid4

ROOT = Path(__file__).resolve().parents[2]
SCENES = Path(__file__).resolve().parent / "Parity" / "scenes.json"
sys.path.insert(0, str(ROOT / "Android" / "Tests"))
sys.dont_write_bytecode = True
from workbench_ui import PACKAGE, WorkbenchDevice

PROFILES = {
    "phone": ("iPhone 17 Pro Max", "pixel_10_pro_xl"),
    "tablet": ("iPad Air 11-inch (M4)", "pixel_tablet"),
}
GEOMETRY_TOLERANCE = 1.0
ATTACHMENT = re.compile(r"parity-([a-z]+)-(structure|screenshot)(?:[_.]|$)")
MANUAL_FIELDS = {
    "entry": "入口", "states": "状态", "gesture": "操作", "verify": "预期结果", "capture": "证据",
}


def run(*arguments, check=True, **options):
    return subprocess.run(arguments, cwd=ROOT, check=check, **options)


def output(*arguments, **options):
    return run(*arguments, stdout=subprocess.PIPE, text=True, **options).stdout.strip()


def write_json(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def scene_manifest():
    data = json.loads(SCENES.read_text(encoding="utf-8"))
    scenes = data["automated"] + data["manual"]
    if len({scene["id"] for scene in scenes}) != len(scenes):
        raise ValueError("验收场景 ID 重复")
    if not data["automated"] or not data["manual"]:
        raise ValueError("验收清单必须包含自动和人工场景")
    if not re.fullmatch(r"[a-f0-9]{40}", data["iosBaseline"]):
        raise ValueError("验收清单缺少完整的 iOS 基准提交")
    for scene in data["manual"]:
        if any(not scene.get(key) for key in MANUAL_FIELDS):
            raise ValueError(f"人工验收场景 {scene['id']} 缺少步骤或证据要求")
    return data


def source_state():
    untracked = run("git", "ls-files", "--others", "--exclude-standard", "-z", stdout=subprocess.PIPE).stdout.split(b"\0")
    untracked_digest = hashlib.sha256()
    for name in untracked[:-1]:
        path = ROOT / os.fsdecode(name)
        untracked_digest.update(name + b"\0")
        if path.is_symlink():
            untracked_digest.update(b"link\0" + hashlib.sha256(os.fsencode(os.readlink(path))).digest())
        else:
            file_digest = hashlib.sha256()
            with path.open("rb") as content:
                for chunk in iter(lambda: content.read(1024 * 1024), b""):
                    file_digest.update(chunk)
            untracked_digest.update(b"file\0" + file_digest.digest())
    return {
        "mobileCommit": output("git", "rev-parse", "HEAD"),
        "submodules": run("git", "submodule", "status", "--recursive",
                          stdout=subprocess.PIPE, text=True).stdout.rstrip(),
        "sourceStatus": output("git", "status", "--short", "--untracked-files=all"),
        "diffSHA256": hashlib.sha256(run("git", "diff", "--binary", "HEAD", stdout=subprocess.PIPE).stdout).hexdigest(),
        "untrackedSHA256": untracked_digest.hexdigest(),
        "sceneSHA256": hashlib.sha256(SCENES.read_bytes()).hexdigest(),
    }


def ios_evidence(args, destination, result):
    language = "Chinese" if args.language == "zh-Hans" else "English"
    test = f"AegiNextMobileUITests/ParityUITests/test{language}{args.orientation.title()}"
    xcresult = result / "apple.xcresult"
    reuse = ["--use-test-bundle", args.apple_test_bundle] if args.apple_test_bundle else []
    process = run(
        ROOT / "Apple/Distribution/build.sh", "--test", "ui", "--destination", destination,
        "--only-testing", test, "--result-bundle", xcresult, "--simulator-appearance", args.appearance,
        *reuse, check=False,
    )
    apple = result / "apple"
    apple.mkdir()
    if xcresult.is_dir():
        with tempfile.TemporaryDirectory(prefix="aeginext-apple-evidence-") as scratch:
            attachments = Path(scratch)
            run("xcrun", "xcresulttool", "export", "attachments", "--path", xcresult, "--output-path", attachments)
            manifest = json.loads((attachments / "manifest.json").read_text(encoding="utf-8"))
            for row in manifest:
                for attachment in row["attachments"]:
                    match = ATTACHMENT.search(attachment["suggestedHumanReadableName"])
                    if match:
                        case, kind = match.groups()
                        extension = "json" if kind == "structure" else "png"
                        shutil.copyfile(attachments / attachment["exportedFileName"], apple / f"{case}.{extension}")
    process.check_returncode()


def build_apple_test_bundle():
    devices = json.loads(output("xcrun", "simctl", "list", "-j", "devices", "available"))["devices"]
    name = PROFILES["phone"][0]
    template = next((device for group in devices.values() for device in group if device["name"] == name), None)
    if template is None:
        raise RuntimeError(f"找不到 iOS 测试构建使用的模拟器模板 {name}")
    run(ROOT / "Apple/Distribution/build.sh", "--build-test-bundle",
        "--destination", f"platform=iOS Simulator,id={template['udid']}")
    products = ROOT / "Apple/build/Products"
    bundles = list(products.glob("AegiNextMobile_iphonesimulator*.xctestrun"))
    if not bundles:
        raise RuntimeError("iOS 构建未生成模拟器 .xctestrun")
    return max(bundles, key=lambda path: path.stat().st_mtime_ns)


def ios_unit_tests(identifiers, destination, result):
    selection = [argument for identifier in identifiers for argument in ("--only-testing", identifier)]
    run(ROOT / "Apple/Distribution/build.sh", "--test", "unit", "--destination", destination,
        "--result-bundle", result / "apple-unit.xcresult", *selection)


def free_emulator_port():
    # Use an available even console port and its next odd adb port.
    for port in range(5554, 5585, 2):
        with socket.socket() as console, socket.socket() as adb:
            try:
                console.bind(("127.0.0.1", port))
                adb.bind(("127.0.0.1", port + 1))
            except OSError:
                continue
            return port
    raise RuntimeError("找不到可供临时 Android 模拟器使用的端口")


def wait_for_boot(device, process, server, name):
    deadline = time.monotonic() + 180
    while time.monotonic() < deadline and process.poll() is None and server.poll() is None:
        try:
            identity = device.command("emu", "avd", "name", timeout=4).decode().splitlines()
            if identity and identity[0] == name:
                if device.shell("getprop", "sys.boot_completed", timeout=4).strip() == b"1":
                    return
        except subprocess.SubprocessError:
            pass
        time.sleep(2)
    raise RuntimeError("临时 Android 模拟器启动失败，查看 android-emulator.log")


def stop(process):
    if process.poll() is None:
        process.terminate()
        try:
            process.wait(timeout=20)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()


@contextmanager
def android_emulator(sdk, image, profile, result):
    avdmanager = sdk / "cmdline-tools/latest/bin/avdmanager"
    emulator = sdk / "emulator/emulator"
    adb = sdk / "platform-tools/adb"
    with tempfile.TemporaryDirectory(prefix="aeginext-avd-", dir="/tmp") as scratch:
        name = f"AegiNextParity_{uuid4().hex[:10]}"
        port = free_emulator_port()
        with socket.socket() as adb_listener:
            adb_listener.bind(("127.0.0.1", 0))
            server_port = adb_listener.getsockname()[1]
        environment = dict(
            os.environ, ANDROID_AVD_HOME=scratch, ANDROID_HOME=str(sdk), ANDROID_USER_HOME=scratch, TMPDIR=scratch,
            ANDROID_ADB_SERVER_PORT=str(server_port), ADB_SERVER_SOCKET=f"tcp:{server_port}",
        )
        device = WorkbenchDevice(adb, f"emulator-{port}", result / "android", environment)
        run(avdmanager, "create", "avd", "--name", name, "--package", image, "--device", profile,
            input="no\n", text=True, env=environment)
        with (result / "android-emulator.log").open("wb") as log:
            server = subprocess.Popen(
                [adb, "server", "nodaemon"], cwd=ROOT, env=environment, stdout=log, stderr=subprocess.STDOUT,
            )
            try:
                process = subprocess.Popen(
                    [emulator, "-avd", name, "-port", str(port), "-no-window", "-no-audio",
                     "-no-boot-anim", "-no-snapshot", "-gpu", "software"],
                    cwd=ROOT, env=environment, stdout=log, stderr=subprocess.STDOUT,
                )
                try:
                    wait_for_boot(device, process, server, name)
                    yield device
                finally:
                    stop(process)
            finally:
                stop(server)


@contextmanager
def android_apk():
    sdk = Path(os.environ.get("ANDROID_HOME") or Path.home() / "Library/Android/sdk").expanduser().resolve()
    if not sdk.is_dir():
        raise ValueError("找不到 Android SDK，请设置 ANDROID_HOME")
    with tempfile.TemporaryDirectory(prefix="aeginext-android-build-") as scratch:
        build_root = Path(scratch).resolve()
        inputs = build_root / "inputs"
        build = build_root / "build"
        environment = dict(os.environ, ANDROID_HOME=str(sdk))
        run(ROOT / "Shared/Distribution/prepare-android-inputs.sh", "--output", inputs, env=environment)
        run("dotnet", "build", ROOT / "Android/AegiNext.Mobile.Android.csproj", "-c", "Debug",
            "--disable-build-servers", "-p:EmbedAssembliesIntoApk=true",
            f"-p:AegiNextBuildRoot={build}", f"-p:AegiNextAndroidInputs={inputs}",
            f"-p:AegiNextSourceRoot={inputs / 'source'}",
            f"-p:CustomAfterDirectoryBuildProps={ROOT / 'Shared/Distribution/IsolatedCoreArtifacts.props'}",
            env=environment)
        apks = list((build / "bin" / "AegiNext.Mobile.Android").glob(f"Debug/*/android-arm64/{PACKAGE}-Signed.apk"))
        if len(apks) != 1:
            raise RuntimeError("Android 构建未生成唯一的已签名 Debug APK")
        yield sdk, apks[0]


def android_evidence(args, profile, result, sdk, apk, ios_finished):
    with android_emulator(sdk, args.android_image, profile, result) as device:
        pixels_per_unit = device.display_scale()
        device.command("install", "--no-incremental", str(apk), timeout=90)
        ios_finished.wait()
        reference = result / "apple" / "welcome.json"
        ios_viewport = None
        if reference.is_file():
            ios_snapshot = json.loads(reference.read_text(encoding="utf-8"))
            device.resize(round(value * pixels_per_unit) for value in ios_snapshot["screen"][2:])
            ios_viewport = ios_snapshot["viewport"]
        device.shell("cmd", "uimode", "night", "yes" if args.appearance == "dark" else "no")
        device.shell("cmd", "locale", "set-app-locales", PACKAGE, "--user", "0", "--locales",
                     "zh-Hans-CN" if args.language == "zh-Hans" else "en-US")
        device.prepare_viewport(args.orientation == "landscape", ios_viewport, pixels_per_unit)
        device.run(args.language, pixels_per_unit)


def logical_bounds(bounds, viewport, pixels_per_unit):
    values = [*bounds, *viewport, pixels_per_unit]
    if len(bounds) != 4 or len(viewport) != 4 or not all(math.isfinite(value) for value in values):
        raise ValueError("无效的布局矩形")
    left, top, width, height = bounds
    screen_x, screen_y, screen_width, screen_height = viewport
    if min(width, height, screen_width, screen_height, pixels_per_unit) <= 0:
        raise ValueError("布局矩形或视口为空")
    return [(left - screen_x) / pixels_per_unit, (top - screen_y) / pixels_per_unit,
            width / pixels_per_unit, height / pixels_per_unit]


def sheet_above_system_navigation(bounds, window):
    left, top, width, height = bounds
    window_bottom = window[1] + window[3]
    return [left, top, width, min(height, window_bottom - top)]


def sheet_inside_safe_area(bounds, window):
    left, top = max(bounds[0], window[0]), max(bounds[1], window[1])
    right = min(bounds[0] + bounds[2], window[0] + window[2])
    bottom = min(bounds[1] + bounds[3], window[1] + window[3])
    return [left, top, max(0, right - left), max(0, bottom - top)]


def compare_case(scene, result, profile, orientation):
    name = scene["id"]
    snapshots = {}
    for platform in ("apple", "android"):
        image = result / platform / f"{name}.png"
        structure = image.with_suffix(".json")
        if image.is_file() and structure.is_file() and image.read_bytes()[:8] == b"\x89PNG\r\n\x1a\n":
            snapshots[platform] = json.loads(structure.read_text(encoding="utf-8"))
    missing = {"apple", "android"}.difference(snapshots)
    if missing:
        return {"id": name, "issues": [f"缺少截图或布局证据 {', '.join(sorted(missing))}"], "logicalBoundsDelta": {}}
    apple, android = (snapshot["nodes"] for snapshot in snapshots.values())
    issues = []
    deltas = {}
    if apple.keys() != android.keys():
        issues.append(f"控件不同。iOS 独有 {sorted(apple.keys() - android.keys())}，"
                      f"Android 独有 {sorted(android.keys() - apple.keys())}")
    for platform, snapshot in snapshots.items():
        viewport = snapshot["viewport"]
        is_landscape = snapshot["screen"][2] > snapshot["screen"][3]
        if is_landscape != (orientation == "landscape"):
            issues.append(f"{platform} 的实际屏幕方向不符合 {orientation}")
        if name == "workbench" and (("phone.timeline" in snapshot["nodes"]) != (profile == "phone")):
            issues.append(f"{platform} 的实际布局不符合 {profile}")
        for bounds in snapshot["nodes"].values():
            logical_bounds(bounds, viewport, snapshot["pixelsPerUnit"])
    scopes = {}
    landscape_phone_sheet = profile == "phone" and orientation == "landscape" and any(key.endswith(".sheet") for key in apple)
    normalize_sheet = sheet_inside_safe_area if landscape_phone_sheet else sheet_above_system_navigation
    for platform, snapshot in snapshots.items():
        window = snapshot.get("windowViewport", snapshot["screen"])
        content = snapshot["viewport"]
        if any(key.endswith(".sheet") for key in snapshot["nodes"]) and "windowViewport" in snapshot:
            content = normalize_sheet(content, window)
        scopes[platform] = {"viewport": content, "windowViewport": window}
    evidence = {}
    for scope in ("viewport", "windowViewport"):
        bounds = [rectangles[scope] for rectangles in scopes.values()]
        sizes = [logical_bounds(viewport, viewport, snapshot["pixelsPerUnit"])[2:]
                 for viewport, snapshot in zip(bounds, snapshots.values())]
        comparable = all(abs(first - second) <= GEOMETRY_TOLERANCE for first, second in zip(*sizes))
        evidence[scope] = (bounds, sizes, comparable)
    unmatched = set()
    for key in scene["geometry"]:
        if key not in apple or key not in android:
            issues.append(f"布局比较缺少 {key}")
            continue
        scope = "windowViewport" if key.endswith(".sheet") else "viewport"
        (apple_viewport, android_viewport), sizes, comparable = evidence[scope]
        if not comparable:
            if scope not in unmatched:
                unmatched.add(scope)
                area = "应用窗口" if scope == "windowViewport" else "内容区域"
                issues.append(f"{area}逻辑视口不匹配，几何待验收。iOS 为 {sizes[0]} pt，Android 为 {sizes[1]} dp")
            continue
        ios = snapshots["apple"]
        droid = snapshots["android"]
        apple_bounds = apple[key]
        android_bounds = android[key]
        if scope == "windowViewport" and all("windowViewport" in snapshot for snapshot in snapshots.values()):
            apple_bounds = normalize_sheet(apple_bounds, apple_viewport)
            android_bounds = normalize_sheet(android_bounds, android_viewport)
        elif landscape_phone_sheet:
            apple_viewport, android_viewport = ios["viewport"], droid["viewport"]
        expected = logical_bounds(apple_bounds, apple_viewport, ios["pixelsPerUnit"])
        actual = logical_bounds(android_bounds, android_viewport, droid["pixelsPerUnit"])
        delta = [abs(a - b) for a, b in zip(expected, actual)]
        deltas[key] = [round(value, 3) for value in delta]
        if max(delta) > GEOMETRY_TOLERANCE:
            issues.append(f"{key} 的左、上边界与宽、高差值 {deltas[key]}，允许误差为 1 个逻辑单位")
    return {"id": name, "issues": issues, "logicalBoundsDelta": deltas,
            "controls": {"apple": sorted(apple), "android": sorted(android)}}


def write_review_page(result, manifest, comparisons, runtime_errors):
    page = [
        "<!doctype html><html lang='zh-Hans'><meta charset='utf-8'>",
        "<title>AegiNext Mobile 双端截图</title>",
        "<style>body{font:16px system-ui,sans-serif;margin:24px} "
        "figure{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:16px;margin:0} "
        "img{max-width:100%;max-height:850px;object-fit:contain;object-position:top left} article{margin-block:24px}</style>",
        "<h1>AegiNext Mobile 双端截图</h1><p>左侧 iOS，右侧 Android。外观与以下人工场景由维护者签核。</p>",
        "<p><a href='evidence.json'>源码与自动验收记录</a></p>",
        *(f"<p>{escape(error)}</p>" for error in runtime_errors),
    ]
    for scene, comparison in zip(manifest["automated"], comparisons):
        name = escape(scene["id"])
        images = []
        for platform, label in (("apple", "iOS"), ("android", "Android")):
            image = f"{platform}/{name}.png"
            if (result / image).is_file():
                images.append(f"<img src='{image}' alt='{label}'>")
            else:
                images.append(f"<p>{label} 无截图</p>")
        page.extend([
            f"<article><h2>{escape(scene['title'])}</h2>",
            f"<figure>{''.join(images)}</figure>",
            "<p>结构与几何检查通过，外观待复核。</p>" if not comparison["issues"] else "",
            *(f"<p>{escape(issue)}</p>" for issue in comparison["issues"]),
            *(f"<details><summary>{label} 控件</summary><pre>{escape(', '.join(comparison['controls'][platform]))}</pre></details>"
              for platform, label in (("apple", "iOS"), ("android", "Android")) if "controls" in comparison),
            "</article>",
        ])
    page.append(f"<h2>人工体验验收</h2><p>iOS 基准 <code>{escape(manifest['iosBaseline'])}</code></p><ol>")
    for scene in manifest["manual"]:
        detail = "".join(
            f"<dt>{label}</dt><dd>{escape(scene[key])}</dd>" for key, label in MANUAL_FIELDS.items()
        )
        page.append(f"<li><h3>{escape(scene['title'])}</h3><p>待人工验收</p><dl>{detail}</dl></li>")
    page.append("</ol></html>")
    (result / "review.html").write_text("\n".join(page), encoding="utf-8")


def write_matrix_review(directory, results, total):
    passed = sum(result["passed"] for result in results)
    rows = []
    for result in results:
        configuration = escape(result["configuration"])
        report = escape(result["review"], quote=True)
        outcome = "通过" if result["passed"] else "有待复核项"
        rows.append(f"<tr><th scope='row'>{configuration}</th><td>{outcome}</td><td><a href='{report}'>双端截图与记录</a></td></tr>")
    page = [
        "<!doctype html><html lang='zh-Hans'><meta charset='utf-8'>",
        "<meta name='viewport' content='width=device-width, initial-scale=1'>",
        "<title>AegiNext Mobile 双端验收矩阵</title>",
        "<style>body{font:16px system-ui,sans-serif;max-width:60rem;margin:1.5rem auto;padding-inline:1rem} "
        "table{border-collapse:collapse;width:100%} th,td{padding:.55rem;text-align:left;border-bottom:1px solid #999}</style>",
        "<h1>AegiNext Mobile 双端验收矩阵</h1>",
        f"<p>已采集 {len(results)}／{total} 组，{passed} 组通过自动结构与几何检查。</p>",
        "<p><a href='matrix.json'>机器可读记录</a></p>",
        "<table><thead><tr><th scope='col'>组合</th><th scope='col'>结果</th><th scope='col'>验收记录</th></tr></thead><tbody>",
        *rows,
        "</tbody></table></html>",
    ]
    (directory / "review.html").write_text("\n".join(page), encoding="utf-8")


def run_pair(args, manifest, start, sdk, apk):
    committed_source = not start["sourceStatus"] and all(line.startswith(" ") for line in start["submodules"].splitlines())
    apple_profile, android_profile = PROFILES[args.profile]
    destination = args.ios_destination or f"platform=iOS Simulator,name={apple_profile}"
    result = args.output.resolve()
    result.mkdir(parents=True)
    evidence = {
        **start, "profile": args.profile, "orientation": args.orientation, "language": args.language,
        "iosBaseline": manifest["iosBaseline"],
        "appearance": args.appearance, "iosDestination": destination,
        "androidDevice": args.android_device or android_profile, "androidImage": args.android_image,
        "appleUnitTests": args.apple_unit_test,
        "committedSource": committed_source, "automaticChecksPassed": False, "manualReviewPending": True,
    }
    write_json(result / "evidence.json", evidence)
    runtime_errors = []
    if args.apple_unit_test:
        try:
            ios_unit_tests(args.apple_unit_test, destination, result)
        except (OSError, subprocess.SubprocessError) as error:
            runtime_errors.append(f"iOS 单测失败。{error}")
    ios_finished = Event()

    def collect_ios():
        try:
            ios_evidence(args, destination, result)
        finally:
            ios_finished.set()

    with ThreadPoolExecutor(max_workers=2) as collection:
        apple = collection.submit(collect_ios)
        android = collection.submit(android_evidence, args, evidence["androidDevice"], result, sdk, apk, ios_finished)
        for platform, capture in (("iOS", apple), ("Android", android)):
            try:
                capture.result()
            except (OSError, RuntimeError, ValueError, subprocess.SubprocessError) as error:
                runtime_errors.append(f"{platform} 设备验收失败。{error}")
    if start != source_state():
        runtime_errors.append("验收期间源码发生变更，请重新采集")
    comparisons = []
    for scene in manifest["automated"]:
        try:
            comparisons.append(compare_case(scene, result, args.profile, args.orientation))
        except (OSError, KeyError, TypeError, ValueError) as error:
            comparisons.append({"id": scene["id"], "issues": [f"布局证据无法比较。{error}"], "logicalBoundsDelta": {}})
    evidence["scenes"] = comparisons
    evidence["runtimeErrors"] = runtime_errors
    evidence["automaticChecksPassed"] = not runtime_errors and not any(comparison["issues"] for comparison in comparisons)
    write_json(result / "evidence.json", evidence)
    write_review_page(result, manifest, comparisons, runtime_errors)
    print(f"双端截图与对齐结果已保存至 {result}")
    return 0 if evidence["automaticChecksPassed"] else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="新建证据目录，建议位于 Shared/build")
    parser.add_argument("--profile", choices=PROFILES, default="phone")
    parser.add_argument("--orientation", choices=("portrait", "landscape"), default="portrait")
    parser.add_argument("--language", choices=("en", "zh-Hans"), default="en")
    parser.add_argument("--appearance", choices=("light", "dark"), default="light")
    parser.add_argument("--matrix", action="store_true", help="使用同一个 Android 构建跑完手机和平板的 16 个显示组合")
    parser.add_argument("--ios-destination", help="本机已安装的 iOS 模拟器型号及运行时")
    parser.add_argument("--apple-unit-test", action="append", default=[], metavar="XCTEST",
                        help="运行受影响的 XCTest 类或方法，可重复指定")
    parser.add_argument("--android-device", help="avdmanager list device 提供的设备型号码")
    parser.add_argument("--android-image", help="已安装的 ARM64 系统镜像，验收要求 Android API 33 或更新")
    parser.add_argument("--allow-dirty", action="store_true", help="允许开发自查，证据标为非提交版本")
    parser.add_argument("--check", action="store_true", help="只检查版本化场景清单")
    args = parser.parse_args()
    args.apple_test_bundle = None
    manifest = scene_manifest()
    if args.check:
        print(f"场景清单有效，{len(manifest['automated'])} 个自动场景，{len(manifest['manual'])} 组人工场景")
        return 0
    if args.output is None or not args.android_image:
        parser.error("设备验收需要 --output 与 --android-image")
    if args.matrix and (args.ios_destination or args.android_device):
        parser.error("--matrix 使用各设备类别的默认型号，单设备测试可指定型号")
    start = source_state()
    committed_source = not start["sourceStatus"] and all(line.startswith(" ") for line in start["submodules"].splitlines())
    if not committed_source and not args.allow_dirty:
        raise RuntimeError("合并验收需要干净的提交。开发自查可指定 --allow-dirty")
    with android_apk() as (sdk, apk):
        if not args.matrix:
            return run_pair(args, manifest, start, sdk, apk)
        args.apple_test_bundle = build_apple_test_bundle()
        args.output.mkdir(parents=True)
        results = []
        for profile, orientation, language, appearance in product(PROFILES, ("portrait", "landscape"), ("en", "zh-Hans"), ("light", "dark")):
            name = f"{profile}-{orientation}-{language}-{appearance}"
            print(f"验收 {name}", flush=True)
            pair = argparse.Namespace(**{**vars(args), "profile": profile, "orientation": orientation,
                                        "language": language, "appearance": appearance, "output": args.output / name,
                                        "apple_unit_test": args.apple_unit_test if not results else []})
            code = run_pair(pair, manifest, start, sdk, apk)
            results.append({"configuration": name, "review": f"{name}/review.html", "passed": code == 0})
            write_json(args.output / "matrix.json", results)
            write_matrix_review(args.output, results, len(PROFILES) * 8)
            if start != source_state():
                raise RuntimeError("验收期间源码发生变更，请重新采集矩阵")
        return int(any(not result["passed"] for result in results))


if __name__ == "__main__":
    def handle_termination(_signum, _frame):
        raise SystemExit(143)

    signal.signal(signal.SIGTERM, handle_termination)
    try:
        sys.exit(main())
    except (OSError, RuntimeError, ValueError, subprocess.SubprocessError) as error:
        sys.exit(str(error))
