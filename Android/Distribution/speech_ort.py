"""Bind the pinned sherpa-onnx Android C API to the app's single ONNX Runtime."""
from pathlib import Path
import hashlib
import os
import struct
import sys
import tempfile

SHERPA = "libsherpa-onnx-c-api.so"
SOURCE_SHA256 = "bec2eeb657c96ed3bc50c309f7b3b7056d388d3cdc657f9404905f9069553751"
RUNTIME_SHA256 = "d3a32ff7ffe197a050152acb7e02ce296eb3ffcbf2ec20151c4f41777579b55c"
BOUND_SHA256 = "daeebe4c9b2c8d1d6605929fe2700bbac856f28973595bc9f212f6ecd85c08e8"
SOURCE_VERSION = b"VERS_1.28.2"
APP_VERSION = b"VERS_1.31.0"


def elf_hash(name):
    value = 0
    for byte in name:
        value = (value << 4) + byte
        value = (value ^ ((value & 0xf0000000) >> 24)) & 0x0fffffff
    return value


def bind_runtime(data, runtime_sha):
    # Both ARM64 binaries are fixed inputs. Recheck the C API imports and rerun the model tests on upgrades.
    if hashlib.sha256(data).hexdigest() != SOURCE_SHA256 or runtime_sha != RUNTIME_SHA256:
        raise ValueError("Unverified sherpa-onnx / ONNX Runtime pair. Check the Android C API bindings before upgrading.")
    # Only the two C entry points OrtGetApiBase and OrtSessionOptionsAppendExecutionProvider_Nnapi
    # use this version requirement. The C API revision requested through GetApi stays unchanged.
    result = bytearray(data)
    section_table = struct.unpack_from("<Q", data, 40)[0]
    entry_size, count = struct.unpack_from("<HH", data, 58)
    sections = [struct.unpack_from("<IIQQQQIIQQ", data, section_table + i * entry_size) for i in range(count)]
    needs, = (row for row in sections if row[1] == 0x6ffffffe)  # SHT_GNU_verneed
    strings = sections[needs[6]][4]
    offset = needs[4]
    for _ in range(needs[7]):
        version, entries, filename, aux, following = struct.unpack_from("<HHIII", data, offset)
        if data.startswith(b"libonnxruntime.so\0", strings + filename):
            expected, _, _, name, _ = struct.unpack_from("<IHHII", data, offset + aux)
            start = strings + name
            if (version != 1 or entries != 1 or expected != elf_hash(SOURCE_VERSION) or
                    not data.startswith(SOURCE_VERSION + b"\0", start) or len(APP_VERSION) != len(SOURCE_VERSION)):
                raise ValueError("Unexpected ONNX Runtime version requirement")
            result[start:start + len(SOURCE_VERSION)] = APP_VERSION
            struct.pack_into("<I", result, offset + aux, elf_hash(APP_VERSION))
            return bytes(result)
        offset += following
    raise ValueError("Missing ONNX Runtime version requirement")


def main(inputs):
    root = Path(__file__).resolve().parents[2]
    info = dict(row.split("=", 1) for row in (inputs / "build-info.txt").read_text().splitlines())
    source = root / "Shared/build/Speech/android-arm64" / SHERPA
    payload = bind_runtime(source.read_bytes(), info["ONNXRuntimeAndroidSHA256"])
    target = inputs / "Speech" / SHERPA
    if target.exists() and target.read_bytes() == payload:
        return
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=target.parent) as stage:
        temporary = Path(stage) / SHERPA
        temporary.write_bytes(payload)
        os.replace(temporary, target)


if __name__ == "__main__":
    main(Path(sys.argv[1]))
