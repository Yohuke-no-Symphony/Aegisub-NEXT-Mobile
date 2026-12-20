"""Host-only checks for Qualcomm QNN input and APK verification."""
import hashlib
import io
import json
from pathlib import Path
import struct
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "Shared/Distribution"))
sys.path.insert(0, str(ROOT / "Android/Distribution"))
from android_native import verify_arm64_library, verify_qnn_library
import prepare_android_qnn
from verify_apk import verify_koumori_variant, verify_qnn_inputs


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def arm64_library(alignment=16384):
    data = bytearray(120)
    data[:6] = b"\x7fELF\x02\x01"
    struct.pack_into("<HH", data, 16, 3, 183)
    struct.pack_into("<Q", data, 32, 64)
    struct.pack_into("<HH", data, 54, 56, 1)
    struct.pack_into("<IIQQQQQQ", data, 64, 1, 4, 0, 0, 0, len(data), len(data), alignment)
    return bytes(data)


def hexagon_skeleton():
    data = bytearray(52)
    data[:6] = b"\x7fELF\x01\x01"
    struct.pack_into("<HH", data, 16, 3, 164)
    return bytes(data)


def zip_bytes(entries):
    output = io.BytesIO()
    with zipfile.ZipFile(output, "w") as archive:
        for name, data in entries.items():
            archive.writestr(name, data)
    return output.getvalue()


class QnnPackagingTests(unittest.TestCase):
    def test_native_alignment_applies_to_arm64_and_not_dsp_skeleton(self):
        verify_arm64_library(io.BytesIO(arm64_library()), "libQnnHtp.so")
        verify_qnn_library(io.BytesIO(hexagon_skeleton()), "libQnnHtpV79Skel.so", "hexagon")
        with self.assertRaisesRegex(ValueError, "16 KB"):
            verify_arm64_library(io.BytesIO(arm64_library(alignment=4096)), "libQnnHtp.so")
        with self.assertRaises(ValueError):
            verify_arm64_library(io.BytesIO(hexagon_skeleton()), "libQnnHtpV79Skel.so")
        with self.assertRaises(ValueError):
            verify_qnn_library(io.BytesIO(hexagon_skeleton()), "libUntrusted.so", "hexagon")

    def test_preparation_reuses_verified_downloads_and_repairs_output(self):
        host = arm64_library()
        skeleton = hexagon_skeleton()
        provider = zip_bytes({"jni/arm64-v8a/libonnxruntime_providers_qnn.so": host})
        runtime = zip_bytes({"jni/arm64-v8a/libQnnHtpV79Skel.so": skeleton, "NOTICE.txt": b"notice"})
        downloads = {"provider.aar": provider, "runtime.aar": runtime, "license.txt": b"license"}
        inputs = {
            "schemaVersion": 1,
            "providerVersion": "test-provider",
            "runtimeVersion": "test-runtime",
            "downloads": {name: {"url": "https://example.invalid/" + name, "sha256": sha256(data)}
                          for name, data in downloads.items()},
            "libraries": {
                "libonnxruntime_providers_qnn.so": {"archive": "provider.aar", "architecture": "arm64", "sha256": sha256(host)},
                "libQnnHtpV79Skel.so": {"archive": "runtime.aar", "architecture": "hexagon", "sha256": sha256(skeleton)},
            },
            "notices": {
                "LICENSE.txt": {"download": "license.txt", "sha256": sha256(b"license")},
                "NOTICE.txt": {"archive": "runtime.aar", "entry": "NOTICE.txt", "sha256": sha256(b"notice")},
            },
        }
        manifest = json.dumps(inputs).encode()
        with tempfile.TemporaryDirectory() as temporary:
            directory = Path(temporary)
            cache = directory / "downloads"
            output = directory / "output"
            lock = directory / "inputs.json"
            cache.mkdir()
            lock.write_bytes(manifest)
            for name, content in downloads.items():
                (cache / name).write_bytes(content)
            with patch.object(prepare_android_qnn, "LOCK_FILE", lock), patch.object(prepare_android_qnn, "urlopen") as network:
                prepare_android_qnn.prepare(output, cache)
                installed = output / "Qnn"
                self.assertTrue(prepare_android_qnn.valid_install(installed, manifest, inputs))
                (installed / "arm64-v8a/libQnnHtpV79Skel.so").write_bytes(b"invalid")
                prepare_android_qnn.prepare(output, cache)
                self.assertTrue(prepare_android_qnn.valid_install(installed, manifest, inputs))
                network.assert_not_called()

    def test_apk_requires_qnn_manifest_hashes_and_expected_payloads(self):
        library = "libonnxruntime_providers_qnn.so"
        skeleton = "libQnnHtpV79Skel.so"
        host = arm64_library()
        dsp = hexagon_skeleton()
        manifest = json.dumps({
            "schemaVersion": 1,
            "libraries": {library: {"architecture": "arm64", "sha256": sha256(host)},
                          skeleton: {"architecture": "hexagon", "sha256": sha256(dsp)}},
            "notices": {"LICENSE.txt": {"sha256": sha256(b"license")}},
        }).encode()
        entries = {"lib/arm64-v8a/" + library: host, "lib/arm64-v8a/" + skeleton: dsp,
                   "assets/Qnn/manifest.json": manifest, "assets/Qnn/Notices/LICENSE.txt": b"license"}
        native = {name for name in entries if name.startswith("lib/")}
        with zipfile.ZipFile(io.BytesIO(zip_bytes(entries))) as apk:
            self.assertEqual(native, verify_qnn_inputs(apk, native, manifest))
        entries["lib/arm64-v8a/" + skeleton] = dsp + b"altered"
        with zipfile.ZipFile(io.BytesIO(zip_bytes(entries))) as apk:
            with self.assertRaisesRegex(ValueError, "摘要错误"):
                verify_qnn_inputs(apk, native, manifest)

    def test_variant_only_admitted_with_matching_base_and_quality_status(self):
        base = {"modelId": "cpu-model", "encoderSha256": "original-digest"}
        model = b"derived encoder"
        variant = {"schemaVersion": 1, "backend": "qnn", "baseModelId": base["modelId"],
                   "baseEncoderSha256": base["encoderSha256"], "validationStatus": "candidate",
                   "encoderFile": "encoder-int8.onnx", "encoderSha256": sha256(model)}
        prefix = "assets/Koumori/Variants/qnn/"
        manifest = json.dumps(variant).encode()
        entries = {prefix + "variant.json": manifest, prefix + variant["encoderFile"]: model}
        with zipfile.ZipFile(io.BytesIO(zip_bytes(entries))) as apk, patch.dict("os.environ", {"AEGINEXT_KOUMORI_TEST_VARIANTS": "0"}):
            with self.assertRaisesRegex(ValueError, "未经质量验收"):
                verify_koumori_variant(apk, base, manifest)
        with zipfile.ZipFile(io.BytesIO(zip_bytes(entries))) as apk, patch.dict("os.environ", {"AEGINEXT_KOUMORI_TEST_VARIANTS": "1"}):
            verify_koumori_variant(apk, base, manifest)
            with self.assertRaises(ValueError):
                verify_koumori_variant(apk, {"modelId": "different", "encoderSha256": base["encoderSha256"]}, manifest)
            with self.assertRaises(ValueError):
                verify_koumori_variant(apk, base, None)
        variant["validationStatus"] = "passed"
        manifest = json.dumps(variant).encode()
        entries[prefix + "variant.json"] = manifest
        with zipfile.ZipFile(io.BytesIO(zip_bytes(entries))) as apk, patch.dict("os.environ", {"AEGINEXT_KOUMORI_TEST_VARIANTS": "0"}):
            verify_koumori_variant(apk, base, manifest)
        entries[prefix + variant["encoderFile"]] = b"tampered payload"
        with zipfile.ZipFile(io.BytesIO(zip_bytes(entries))) as apk:
            with self.assertRaisesRegex(ValueError, "摘要错误"):
                verify_koumori_variant(apk, base, manifest)


if __name__ == "__main__":
    unittest.main()
