"""Exercise native encoder validation and Apple variant filtering without building an app."""

import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[2]
VERIFY = ROOT / "Shared/Distribution/verify_koumori_native.py"
APPLE = ROOT / "Apple/Distribution/koumori-assets.sh"


def sha(data):
    return hashlib.sha256(data).hexdigest()


class NativeDistributionTests(unittest.TestCase):
    def setUp(self):
        self.scratch = tempfile.TemporaryDirectory()
        self.directory = Path(self.scratch.name)
        self.model = self.directory / "model"
        self.model.mkdir()
        self.base = {"modelId": "base-model", "encoderSha256": sha(b"base encoder")}
        (self.model / "manifest.json").write_text(json.dumps(self.base))
        self.variants = self.directory / "variants"
        self.native = self.variants / "coreml-native"
        self.encoder = self.native / "encoder.mlmodelc"
        self.encoder.mkdir(parents=True)
        (self.encoder / "weights").mkdir()
        (self.encoder / "model.mil").write_bytes(b"graph")
        (self.encoder / "weights" / "weight.bin").write_bytes(b"weights")
        (self.encoder / "权重.txt").write_bytes(b"metadata")
        files = {str(path.relative_to(self.encoder)): sha(path.read_bytes())
                 for path in self.encoder.rglob("*") if path.is_file()}
        root = b"".join(path.encode("utf-8") + b"\0" + files[path].encode("ascii") + b"\n"
                        for path in sorted(files, key=lambda name: name.encode("utf-8")))
        self.manifest = {"schemaVersion": 1, "backend": "coreml-native", "precision": "mixed-fp16",
                         "baseModelId": self.base["modelId"], "baseEncoderSha256": self.base["encoderSha256"],
                         "encoderFile": "encoder.mlmodelc", "encoderSha256": sha(root), "files": files,
                         "validationStatus": "passed"}
        self.write_native()

    def tearDown(self):
        self.scratch.cleanup()

    def write_native(self):
        (self.native / "variant.json").write_text(json.dumps(self.manifest))

    def verify(self, *args):
        return subprocess.run(["python3", "-B", str(VERIFY), str(self.model), str(self.native), *args],
                              capture_output=True, text=True)

    def shell(self, body, *, test_variants="0", args=()):
        environment = dict(os.environ, AEGINEXT_KOUMORI_VARIANTS_DIR=str(self.variants),
                           AEGINEXT_KOUMORI_TEST_VARIANTS=test_variants)
        return subprocess.run(["bash", "-euo", "pipefail", "-c", 'fail() { echo "$1" >&2; exit 1; }; source "$1"; '+body,
                               "test", str(APPLE), str(self.model), *map(str, args)], env=environment,
                              capture_output=True, text=True)

    def make_onnx(self, status="passed"):
        source = self.variants / "coreml"
        source.mkdir()
        data = b"onnx encoder"
        (source / "encoder.onnx").write_bytes(data)
        (source / "variant.json").write_text(json.dumps({"schemaVersion": 1, "backend": "coreml", "precision": "fp16",
            "baseModelId": self.base["modelId"], "baseEncoderSha256": self.base["encoderSha256"],
            "encoderFile": "encoder.onnx", "encoderSha256": sha(data), "validationStatus": status}))

    def test_valid_tree_and_candidate_status(self):
        result = self.verify()
        self.assertEqual(0, result.returncode, result.stderr)
        self.manifest["validationStatus"] = "candidate"
        self.write_native()
        self.assertNotEqual(0, self.verify().returncode)
        result = self.verify("--allow-candidate")
        self.assertEqual(0, result.returncode, result.stderr)

    def test_wrong_file_digest(self):
        (self.encoder / "weights" / "weight.bin").write_bytes(b"wrong")
        self.assertIn("file checksum mismatch", self.verify().stderr)

    def test_wrong_root_digest(self):
        self.manifest["encoderSha256"] = sha(b"wrong root")
        self.write_native()
        self.assertIn("root checksum mismatch", self.verify().stderr)

    def test_missing_and_unexpected_file(self):
        (self.encoder / "model.mil").rename(self.encoder / "other.mil")
        self.assertIn("file set mismatch", self.verify().stderr)

    def test_symbolic_file_rejected(self):
        path = self.encoder / "model.mil"
        path.unlink()
        path.symlink_to(self.model / "manifest.json")
        self.assertIn("Unsupported encoder tree entry", self.verify().stderr)

    def test_symbolic_directory_rejected(self):
        path = self.encoder / "weights"
        path.rename(self.directory / "external")
        path.symlink_to(self.directory / "external", target_is_directory=True)
        self.assertIn("Unsupported encoder tree entry", self.verify().stderr)

    def test_path_escape_is_rejected(self):
        self.manifest["files"]["../manifest.json"] = sha(b"outside")
        self.write_native()
        self.assertIn("Invalid relative POSIX path", self.verify().stderr)

    def test_duplicate_json_keys_rejected(self):
        manifest = self.native / "variant.json"
        manifest.write_text(manifest.read_text()[:-1] + ',"validationStatus":"passed"}')
        self.assertIn("Duplicate manifest key", self.verify().stderr)

    def test_backends_filtered_independently(self):
        self.make_onnx()
        self.manifest["validationStatus"] = "candidate"
        self.write_native()
        result = self.shell('for backend in "${apple_koumori_backends[@]}"; do prepare_koumori_variant "$backend" "$2"; done')
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue((self.model / "Variants/coreml/encoder.onnx").is_file())
        self.assertFalse((self.model / "Variants/coreml-native").exists())

        result = self.shell('prepare_koumori_variant coreml-native "$2"', test_variants="1")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue((self.model / "Variants/coreml-native/encoder.mlmodelc/weights/weight.bin").is_file())

    def test_native_passed_is_retained_when_onnx_candidate(self):
        self.make_onnx("candidate")
        result = self.shell('for backend in "${apple_koumori_backends[@]}"; do prepare_koumori_variant "$backend" "$2"; done')
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue((self.model / "Variants/coreml-native/variant.json").is_file())
        self.assertFalse((self.model / "Variants/coreml").exists())

    def test_archive_provenance_and_status(self):
        self.make_onnx()
        result = self.shell('for backend in "${apple_koumori_backends[@]}"; do prepare_koumori_variant "$backend" "$2"; done')
        self.assertEqual(0, result.returncode, result.stderr)
        info = self.directory / "build-info.txt"
        packaged = self.model / "Variants"
        keys = {"coreml": "KoumoriVariantManifestSHA256", "coreml-native": "KoumoriNativeVariantManifestSHA256"}

        def write_info(backends):
            info.write_text("".join(f"{keys[b]}={sha((packaged / b / 'variant.json').read_bytes())}\n" for b in backends))

        write_info(keys)
        command = 'verify_apple_koumori_variants "$2" "$3" 0'
        result = self.shell(command, test_variants="1", args=(info,))
        self.assertEqual(0, result.returncode, result.stderr)
        write_info(["coreml"])
        self.assertIn("Unrecorded Apple Koumori variant", self.shell(command, args=(info,)).stderr)
        manifest = packaged / "coreml-native/variant.json"
        candidate = json.loads(manifest.read_text())
        candidate["validationStatus"] = "candidate"
        manifest.write_text(json.dumps(candidate))
        write_info(keys)
        self.assertNotEqual(0, self.shell(command, test_variants="1", args=(info,)).returncode)

    @unittest.skipUnless(sys.platform == "darwin", "The Apple resource copy uses ditto.")
    def test_resource_copy_filters_only_the_unvalidated_backend(self):
        self.make_onnx()
        self.manifest["validationStatus"] = "candidate"
        self.write_native()
        result = self.shell('for backend in "${apple_koumori_backends[@]}"; do prepare_koumori_variant "$backend" "$2"; done',
                            test_variants="1")
        self.assertEqual(0, result.returncode, result.stderr)
        engine = self.directory / "engine"
        engine.mkdir()
        self.model.rename(engine / "Koumori")
        (engine / "KoumoriNotices").mkdir()
        common = ROOT / "Apple/Distribution/common.sh"
        bridge = subprocess.check_output(["bash", "-c", 'source "$1"; mobile_bridge_sha256', "test", str(common)],
                                         text=True).strip()
        files = engine / "Koumori/Variants"
        (engine / "build-info.txt").write_text(f"MobileBridgeSHA256={bridge}\n"
            f"KoumoriVariantManifestSHA256={sha((files / 'coreml/variant.json').read_bytes())}\n"
            f"KoumoriNativeVariantManifestSHA256={sha((files / 'coreml-native/variant.json').read_bytes())}\n")
        build = self.directory / "build"
        destination = build / "Test.app/Models/Koumori/Variants"
        embed = ROOT / "Apple/Distribution/embed-renderer.sh"
        environment = dict(os.environ, AEGINEXT_NATIVE_DIR=str(engine), AEGINEXT_SHARED_RENDERER="NO",
                           TARGET_BUILD_DIR=str(build), UNLOCALIZED_RESOURCES_FOLDER_PATH="Test.app", CONFIGURATION="Release")
        for allow in ("1", "0"):
            result = subprocess.run([str(embed)], env=dict(environment, AEGINEXT_KOUMORI_TEST_VARIANTS=allow),
                                    capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertTrue((destination / "coreml/encoder.onnx").is_file())
            self.assertEqual(allow == "1", (destination / "coreml-native/encoder.mlmodelc/model.mil").is_file())


if __name__ == "__main__":
    unittest.main()
