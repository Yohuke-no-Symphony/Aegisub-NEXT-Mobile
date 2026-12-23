"""Offline checks for the pinned sherpa-onnx / ONNX Runtime ABI pair."""
import hashlib
from pathlib import Path
import sys
import unittest
import zipfile

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "Android/Distribution"))
import speech_ort

ARCHIVE = ROOT / "Shared/build/Speech/downloads/android.nupkg"


class SpeechBindingTests(unittest.TestCase):
    def test_unknown_inputs_are_rejected(self):
        with self.assertRaisesRegex(ValueError, "Unverified"):
            speech_ort.bind_runtime(b"invalid", speech_ort.RUNTIME_SHA256)

    @unittest.skipUnless(ARCHIVE.is_file(), "Build Android speech dependencies first.")
    def test_verified_version_binding_is_deterministic(self):
        with zipfile.ZipFile(ARCHIVE) as archive:
            original = archive.read("runtimes/android-arm64/native/" + speech_ort.SHERPA)
        with self.assertRaisesRegex(ValueError, "Unverified"):
            speech_ort.bind_runtime(original, "other-runtime")
        bound = speech_ort.bind_runtime(original, speech_ort.RUNTIME_SHA256)
        self.assertEqual(len(bound), len(original))
        self.assertIn(speech_ort.APP_VERSION, bound)
        self.assertNotIn(speech_ort.SOURCE_VERSION, bound)
        self.assertEqual(hashlib.sha256(bound).hexdigest(), speech_ort.BOUND_SHA256)


if __name__ == "__main__":
    unittest.main()
