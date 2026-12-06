"""Run the Android audio track height scenario on a fresh temporary emulator."""

import argparse
import os
from pathlib import Path
import re
import runpy
import tempfile
import time

from workbench_ui import DUMP_PATH, PACKAGE


IMAGE = "system-images;android-37.1;google_apis_playstore_ps16k;arm64-v8a"


def wait_for_node(device, predicate, description):
    deadline = time.monotonic() + 24
    related = []
    while time.monotonic() < deadline:
        related = []
        for node in device.document().iter("node"):
            if predicate(node):
                return node
            resource = node.get("resource-id", "")
            label = node.get("content-desc") or node.get("text", "")
            if any(token in (resource + " " + label).lower() for token in ("audio", "timeline", "waveform", "spectrogram", "波形", "语谱")):
                related.append((resource, label, node.get("bounds", "")))
        time.sleep(.2)
    raise RuntimeError(f"Android did not show {description}; related nodes: {related}")


def wait_for_text(device, identifier, expected):
    resource = f"{PACKAGE}:id/{identifier}"
    return wait_for_node(device, lambda node: (node.get("resource-id") == resource and node.get("text") == expected)
                         or node.get("content-desc") == expected, expected)


def tap_description(device, description):
    node = wait_for_node(device, lambda node: node.get("content-desc") == description, description)
    left, top, right, bottom = map(int, re.findall(r"-?\d+", node.get("bounds", "")))
    device.shell("input", "tap", str((left + right) // 2), str((top + bottom) // 2))


def resize(device, kind, previous, movement):
    identifier = f"timeline_audio_{kind.lower()}"
    node = wait_for_text(device, identifier, f"{kind} track height {previous} dp")
    left, _, right, bottom = map(int, re.findall(r"-?\d+", node.get("bounds", "")))
    scale = device.display_scale()
    x = (left + right) // 2
    y = bottom - round(6 * scale)
    device.shell("input", "swipe", str(x), str(y), str(x), str(y + round(movement * scale)), "320")
    wait_for_text(device, identifier, f"{kind} track height {previous + movement} dp")


def open_project(device):
    device.start()
    device.tap("welcome.new")
    device.wait_for(["workbench.timeline"])


def verify(device):
    try:
        open_project(device)
        resize(device, "Waveform", 44, 20)
        tap_description(device, "Show spectrogram")
        resize(device, "Spectrogram", 68, -12)
        wait_for_text(device, "timeline_audio_waveform", "Waveform track height 64 dp")

        device.tap_project_action("workbench.settings")
        device.tap("settings.audio.analysis")
        wait_for_text(device, "settings_audio_waveform_track_height", "Waveform track height  64 dp")
        wait_for_text(device, "settings_audio_spectrogram_track_height", "Spectrogram track height  56 dp")
        tap_description(device, "Increase Waveform track height")
        wait_for_text(device, "settings_audio_waveform_track_height", "Waveform track height  65 dp")

        device.close()
        open_project(device)
        wait_for_text(device, "timeline_audio_waveform", "Waveform track height 65 dp")
        wait_for_text(device, "timeline_audio_spectrogram", "Spectrogram track height 56 dp")
    finally:
        device.close()
        device.shell("rm", "-f", DUMP_PATH)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--image", default=IMAGE)
    args = parser.parse_args()
    sdk = Path(os.environ.get("ANDROID_HOME") or Path.home() / "Library/Android/sdk")
    parity = runpy.run_path(str(Path(__file__).resolve().parents[2] / "Shared/Tests/run-parity.py"))
    with tempfile.TemporaryDirectory(prefix="aeginext-android-track-height-") as scratch:
        scratch = Path(scratch)
        try:
            with parity["android_emulator"](sdk, args.image, parity["PROFILES"]["phone"][1], scratch) as device:
                device.command("install", "--no-incremental", str(args.apk.resolve()), timeout=90)
                device.shell("cmd", "locale", "set-app-locales", PACKAGE, "--user", "0", "--locales", "en-US")
                verify(device)
        except RuntimeError:
            log = scratch / "android-emulator.log"
            if log.exists():
                print("\n".join(log.read_text(errors="replace").splitlines()[-12:]))
            raise
    print("Android audio track height scenario passed.")


if __name__ == "__main__":
    main()
