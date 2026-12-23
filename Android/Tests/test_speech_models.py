"""Offline ARM64 speech test. Set AEGINEXT_SPEECH_FIXTURES to the same local directory used by MobileSpeechModelTests."""
import os
from pathlib import Path
import runpy
import signal
import subprocess
import tempfile
import unittest
import wave
import zipfile

ROOT = Path(__file__).resolve().parents[2]
DEFAULT_APK = ROOT / "Android/bin/Debug/net10.0-android36.0/android-arm64/com.yosymph.aeginext.mobile-Signed.apk"
MODELS = ("model.onnx", "embedding.onnx", "voxlock_enroll.onnx", "voxlock_chunk.onnx", "ggml-large-v3-q5_0.bin")
LIBRARIES = ("libaeginext_speech.so", "libsherpa-onnx-c-api.so", "libonnxruntime.so")


def compiler(sdk):
    if ndk := os.environ.get("ANDROID_NDK_HOME"):
        root = Path(ndk)
    else:
        root = max((sdk / "ndk").glob("[0-9]*"), key=lambda item: tuple(map(int, item.name.split("."))))
    return next(root.glob("toolchains/llvm/prebuilt/*/bin/aarch64-linux-android34-clang"))


class SpeechModelTests(unittest.TestCase):
    @unittest.skipUnless(os.environ.get("AEGINEXT_SPEECH_FIXTURES"), "Set AEGINEXT_SPEECH_FIXTURES for offline speech tests.")
    def test_packaged_cpu_libraries(self):
        fixtures = Path(os.environ["AEGINEXT_SPEECH_FIXTURES"]).resolve()
        sdk = Path(os.environ.get("ANDROID_HOME", Path.home() / "Library/Android/sdk")).resolve()
        image = os.environ.get("AEGINEXT_ANDROID_IMAGE", "system-images;android-37.1;google_apis_playstore_ps16k;arm64-v8a")
        apk = Path(os.environ.get("AEGINEXT_SPEECH_APK", DEFAULT_APK))
        parity = runpy.run_path(str(ROOT / "Shared/Tests/run-parity.py"))
        with tempfile.TemporaryDirectory(prefix="aeginext-speech-arm64-") as scratch:
            stage = Path(scratch)
            with zipfile.ZipFile(apk) as package:
                for name in LIBRARIES:
                    (stage / name).write_bytes(package.read("lib/arm64-v8a/" + name))
            with wave.open(str(fixtures / "jfk.wav")) as audio:
                self.assertEqual((audio.getframerate(), audio.getnchannels(), audio.getsampwidth()), (16000, 1, 2))
                (stage / "jfk.s16").write_bytes(audio.readframes(audio.getnframes()))
            subprocess.run([compiler(sdk), "-std=c11", "-O2", "-Wall", "-Werror",
                            ROOT / "Android/Tests/Speech/native_models.c", "-L", stage, "-laeginext_speech",
                            "-lm", "-Wl,-z,max-page-size=16384", "-o", stage / "probe"], check=True)
            # The parity helper verifies the temporary AVD identity and runs its own adb server.
            with parity["android_emulator"](sdk, image, parity["PROFILES"]["phone"][1], stage) as device:
                destination = "/data/local/tmp/aeginext-speech"
                device.shell("mkdir", destination)
                paths = [stage / name for name in (*LIBRARIES, "jfk.s16", "probe")]
                paths.extend(fixtures / name for name in MODELS)
                device.command("push", "-Z", *map(str, paths), destination + "/", timeout=240)
                try:
                    output = device.shell("cd", destination, "&&", "LD_LIBRARY_PATH=.", "./probe", timeout=600).decode()
                except subprocess.CalledProcessError as error:
                    self.fail(f"Native process returned {error.returncode}\n{error.output.decode(errors='replace')}")
                print(output)
                self.assertIn("CPU Whisper recognized expected keyword", output)


if __name__ == "__main__":
    def terminate(_signum, _frame):
        raise SystemExit(143)

    signal.signal(signal.SIGTERM, terminate)
    unittest.main()
