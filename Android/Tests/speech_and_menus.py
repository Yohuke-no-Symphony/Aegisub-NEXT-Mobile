"""Exercise speech settings, anchored Android menus and library presets on a disposable phone."""

import argparse
import os
from pathlib import Path
import re
import runpy
import tempfile
import time

from audio_track_heights import IMAGE
from workbench_ui import DUMP_PATH, PACKAGE


def wait_node(device, match, description):
    deadline = time.monotonic() + 16
    while time.monotonic() < deadline:
        for node in device.document().iter("node"):
            if match(node):
                return node
        time.sleep(.25)
    raise RuntimeError(f"Missing {description}")


def labeled(device, *names):
    return wait_node(device, lambda row: row.get("content-desc") in names or row.get("text") in names, names)


def tap(device, node):
    left, top, right, bottom = map(int, re.findall(r"-?\d+", node.get("bounds", "")))
    device.shell("input", "tap", str((left + right) // 2), str((top + bottom) // 2))


def opened_menu(device, identifier):
    left, top, width, height = device.wait_for([identifier])[identifier]
    device.tap(identifier)
    x, y, w, h = device.wait_for(["workbench.popup.menu"])["workbench.popup.menu"]
    tolerance = round(10 * device.display_scale())
    if not x <= left + width / 2 <= x + w + tolerance:
        raise RuntimeError(f"{identifier} popup misses its horizontal anchor")
    if min(abs(y - top - height), abs(y + h - top)) > tolerance:
        raise RuntimeError(f"{identifier} popup detached from trigger {top, height} vs {y, h}")


def open_library(device):
    device.tap("welcome.library")
    tabs = ["library.styles", "library.effects", "library.voices", "library.videoPresets", "library.transfer"]
    nodes = device.wait_for(tabs)
    if len({(nodes[key][1], nodes[key][3]) for key in tabs}) != 1:
        raise RuntimeError(f"Uneven library tabs {nodes}")


def check_library(device):
    open_library(device)
    device.tap("library.videoPresets")
    device.assert_enabled("library.new.videoPreset")
    device.tap("library.new.videoPreset")
    device.tap("library.name")
    device.shell("input", "text", "Parity720")
    device.assert_enabled("library.save")
    device.tap("library.save")
    tap(device, labeled(device, "Parity720"))
    device.wait_for(["library.name"])
    labeled(device, "Parity720")
    device.tap("library.back")
    tap(device, labeled(device, "Delete Parity720", "删除 Parity720"))
    tap(device, labeled(device, "Delete", "DELETE", "删除"))
    device.assert_enabled("library.new.videoPreset")
    if any("Parity720" in (row.get("content-desc", "") + row.get("text", ""))
           for row in device.document().iter("node")):
        raise RuntimeError("Deleted preset remained in the library")
    device.tap("library.close")
    print("Library preset create, edit and delete passed", flush=True)


def check_menus(device):
    device.tap("welcome.new")
    opened_menu(device, "workbench.project")
    device.shell("input", "keyevent", "BACK")
    device.wait_for(["workbench.project"])
    device.tap("phone.subtitles")
    opened_menu(device, "subtitles.track")
    device.tap("subtitles.track.manage")
    device.wait_for(["workbench.popup.menu", "workbench.popup.back"])
    device.shell("input", "keyevent", "BACK")
    device.wait_for(["workbench.popup.menu", "subtitles.track.manage"])
    device.shell("input", "keyevent", "BACK")
    device.wait_for(["subtitles.track"])
    opened_menu(device, "subtitles.filter")
    x, y, width, _ = device.wait_for(["workbench.popup.menu"])["workbench.popup.menu"]
    device.shell("input", "tap", str(x + width // 2), str(y - round(24 * device.display_scale())))
    device.wait_for(["subtitles.track"])
    device.reveal_subtitle_toolbar_end()
    device.tap("subtitles.speechAnalysis")
    device.wait_for(["workbench.speechAnalysis", "speechAnalysis.settings", "workbench.preview"])
    device.tap("speechAnalysis.speakers")
    device.tap("speechAnalysis.transcription")
    device.tap("phone.more")
    device.tap("workbench.more.speechAnalysis")
    device.wait_for(["workbench.speechAnalysis", "speechAnalysis.analyze"])
    print("Anchors, nested back, outside dismissal and speech entry points passed", flush=True)


def check_devices(device):
    device.tap("speechAnalysis.settings")
    opened_menu(device, "speech.device.koumori")
    if labeled(device, "GPU").get("enabled") != "false":
        raise RuntimeError("Unverified GPU option is enabled")
    tap(device, labeled(device, "CPU"))
    device.wait_for(["speech.models"])
    device.tap("speech.models")
    tap(device, labeled(device, "Installed", "已安装"))
    tap(device, labeled(device, "Available", "Available to install", "可安装"))
    device.tap("settings.back")
    device.reveal("speech.device.whisper", "speech.device.speakers")
    opened_menu(device, "speech.device.whisper")
    if labeled(device, "NPU").get("enabled") != "false":
        raise RuntimeError("Unsupported Whisper NPU is enabled")
    device.shell("input", "keyevent", "BACK")
    device.close()
    device.start()
    device.tap("welcome.new")
    device.tap_project_action("workbench.settings")
    device.tap("settings.speech.analysis")
    wait_node(device, lambda row: row.get("resource-id") == f"{PACKAGE}:id/speech_device_koumori" and
              "CPU" in row.get("text", ""), "persisted Koumori CPU preference")
    device.reveal("speech.device.whisper", "speech.device.speakers")
    for suffix in ("whisper", "speakers"):
        wait_node(device, lambda row: row.get("resource-id") == f"{PACKAGE}:id/speech_device_{suffix}" and
                  "CPU" not in row.get("text", ""), f"independent {suffix} preference")
    device.tap("settings.back")
    device.tap("settings.close")
    print("Device availability, model tabs and persisted independent preferences passed", flush=True)


def check_rich_editing(device):
    def dismiss_keyboard():
        if b"mInputShown=true" in device.shell("dumpsys", "input_method"):
            device.shell("input", "keyevent", "BACK")

    def check_text_and_bold():
        wait_node(device, lambda row: row.get("resource-id") == f"{PACKAGE}:id/subtitle_rich_text" and
                  row.get("text") == "AA", "typed rich subtitle")
        wait_node(device, lambda row: row.get("resource-id") == f"{PACKAGE}:id/subtitle_rich_bold" and
                  row.get("selected") == "true", "bold style after editing")

    device.tap("phone.subtitles")
    device.tap("subtitles.add")
    device.assert_enabled("subtitles.details")
    dismiss_keyboard()
    device.tap("subtitles.details")
    device.tap("subtitle.rich.bold")
    device.tap("subtitle.rich.text")
    device.shell("input", "text", "AA")
    check_text_and_bold()
    opened_menu(device, "subtitle.rich.more")
    device.shell("input", "keyevent", "BACK")
    check_text_and_bold()
    dismiss_keyboard()
    tap(device, labeled(device, "Done", "完成"))
    device.tap("subtitles.details")
    device.tap("subtitle.rich.select.all")
    check_text_and_bold()
    tap(device, labeled(device, "Done", "完成"))
    x, y, width, height = device.wait_for(["subtitles.row.select"])["subtitles.row.select"]
    x, y = x + width // 2, y + height // 2
    device.shell("input", "swipe", str(x), str(y), str(x), str(y), "900")
    left, top, menu_width, menu_height = device.wait_for(["workbench.popup.menu"])["workbench.popup.menu"]
    if not left <= x <= left + menu_width or min(abs(top - y), abs(top + menu_height - y)) > 10 * device.display_scale():
        raise RuntimeError("Long-press menu detached from subtitle row")
    device.shell("input", "keyevent", "BACK")
    device.wait_for(["subtitles.row.select"])
    device.tap("phone.styles")
    tap(device, labeled(device, "Rich Text", "富文本"))
    device.tap("subtitle.rich.text")
    device.shell("input", "keycombination", "KEYCODE_CTRL_LEFT", "KEYCODE_A")
    device.shell("input", "text", "BB")
    wait_node(device, lambda row: row.get("resource-id") == f"{PACKAGE}:id/subtitle_rich_text" and
              row.get("text") == "BB", "uncommitted styles panel text")
    dismiss_keyboard()
    tap(device, labeled(device, "Undo", "撤销"))
    check_text_and_bold()
    print("Rich text insert style, menu focus, reopen and embedded editor undo passed", flush=True)


def check_landscape(device):
    device.tap("phone.more")
    device.tap("workbench.more.speechAnalysis")
    device.wait_for(["workbench.speechAnalysis"])
    device.rotate(True)
    nodes = device.wait_for(["workbench.speechAnalysis", "speechAnalysis.settings", "workbench.preview", "phone.more"])
    px, py, pw, ph = nodes["workbench.preview"]
    sx, sy, sw, sh = nodes["workbench.speechAnalysis"]
    if px + pw > sx or max(py, sy) >= min(py + ph, sy + sh) or sw <= pw:
        raise RuntimeError(f"Unexpected landscape speech panel and preview layout {nodes}")
    device.tap("speechAnalysis.transcription")
    device.rotate(False)
    device.wait_for(["workbench.speechAnalysis", "workbench.preview", "phone.more"])
    print("Landscape speech panel, preview and persistent phone tabs passed", flush=True)


def verify(device, display_only=False):
    device.start()
    if display_only:
        open_library(device)
        device.tap("library.close")
        device.tap("welcome.new")
    else:
        check_library(device)
        check_menus(device)
        check_devices(device)
    check_landscape(device)
    check_rich_editing(device)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--image", default=IMAGE)
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--display-only", action="store_true", help="Run only rotation, long press and rich input")
    args = parser.parse_args()
    sdk = Path(os.environ.get("ANDROID_HOME") or Path.home() / "Library/Android/sdk")
    parity = runpy.run_path(str(Path(__file__).resolve().parents[2] / "Shared/Tests/run-parity.py"))
    with tempfile.TemporaryDirectory(prefix="aeginext-android-speech-") as scratch:
        with parity["android_emulator"](sdk, args.image, parity["PROFILES"]["phone"][1], Path(scratch)) as device:
            device.command("install", "--no-incremental", str(args.apk.resolve()), timeout=120)
            device.shell("cmd", "locale", "set-app-locales", PACKAGE, "--user", "0", "--locales", "en-US")
            try:
                verify(device, args.display_only)
            except Exception:
                if args.evidence:
                    args.evidence.mkdir(exist_ok=True, parents=True)
                    device.output = args.evidence
                    device.capture_failure()
                raise
            finally:
                device.close()
                device.shell("rm", "-f", DUMP_PATH)


if __name__ == "__main__":
    main()
