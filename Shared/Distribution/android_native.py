"""Inspect the ELF headers of native Android build inputs and packaged libraries."""
import hashlib
import re
import struct


def digest_stream(stream):
    digest = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b""):
        digest.update(block)
    return digest.hexdigest()


def verify_arm64_library(stream, name):
    header = stream.read(64)
    if len(header) != 64 or header[:6] != b"\x7fELF\x02\x01" or struct.unpack_from("<H", header, 18)[0] != 183:
        raise ValueError(f"原生库不是 AArch64 ELF64：{name}")
    offset = struct.unpack_from("<Q", header, 32)[0]
    size, count = struct.unpack_from("<HH", header, 54)
    if size < 56 or not count:
        raise ValueError(f"无效 ELF 程序头：{name}")
    stream.seek(offset)
    found = False
    for _ in range(count):
        program = stream.read(size)
        if len(program) != size:
            raise ValueError(f"ELF 程序头截断：{name}")
        kind, _, file_offset, address, _, _, _, alignment = struct.unpack_from("<IIQQQQQQ", program)
        if kind == 1:
            found = True
            if alignment < 16384 or (address - file_offset) % 16384:
                raise ValueError(f"原生库未按 16 KB 对齐：{name}")
    if not found:
        raise ValueError(f"原生库缺少可加载段：{name}")


def verify_qnn_library(stream, name, architecture):
    if architecture == "arm64":
        verify_arm64_library(stream, name)
        return
    # The vendor's AAR places Hexagon DSP skeletons beside its ARM64 host libraries.
    # FastRPC reads these payloads for the DSP, so Android's ARM64 page alignment does not apply.
    if architecture != "hexagon" or not re.fullmatch(r"libQnn(?:Dsp|Htp)V[0-9]+Skel\.so", name):
        raise ValueError(f"未知 QNN 原生资源类型：{name}")
    header = stream.read(52)
    if len(header) != 52 or header[:6] != b"\x7fELF\x01\x01" or struct.unpack_from("<H", header, 18)[0] != 164:
        raise ValueError(f"QNN DSP skeleton 不是 Hexagon ELF32：{name}")
