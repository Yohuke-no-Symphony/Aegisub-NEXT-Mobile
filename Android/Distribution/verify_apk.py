"""Validate ARM64 ELF load segments and the bundled offline model in the signed package."""
import hashlib
import json
import struct
import zipfile


def digest_stream(stream):
    digest = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b""):
        digest.update(block)
    return digest.hexdigest()


def verify_library(archive, name):
    with archive.open(name) as stream:
        header = stream.read(64)
        if header[:6] != b"\x7fELF\x02\x01" or len(header) != 64 or struct.unpack_from("<H", header, 18)[0] != 183:
            raise ValueError(f"原生库不是 AArch64 ELF64：{name}")
        offset = struct.unpack_from("<Q", header, 32)[0]
        size, count = struct.unpack_from("<HH", header, 54)
        if size < 56 or not count:
            raise ValueError(f"无效 ELF 程序头：{name}")
        stream.seek(offset)
        found = False
        for _ in range(count):
            kind, _, file_offset, address, _, _, _, alignment = struct.unpack_from("<IIQQQQQQ", stream.read(size))
            if kind == 1:
                found = True
                if alignment < 16384 or (address - file_offset) % 16384:
                    raise ValueError(f"原生库未按 16 KB 对齐：{name}")
        if not found:
            raise ValueError(f"原生库缺少可加载段：{name}")


def verify_apk(path, expected_manifest, expected_avc, expected_license, expected_ort):
    with zipfile.ZipFile(path) as archive:
        names = set(archive.namelist())
        native = {name for name in names if name.startswith("lib/") and name.endswith(".so")}
        required = {"libSkiaSharp.so", "libHarfBuzzSharp.so", "libonnxruntime.so", "libaeginext_avc.so"}
        if {name.split("/")[1] for name in native} != {"arm64-v8a"} or not required <= {name.split("/")[-1] for name in native}:
            raise ValueError("APK 必须仅含 arm64-v8a，且包含 Skia、HarfBuzz、ONNX Runtime 和备用 AVC 编码器。")
        for name in native:
            verify_library(archive, name)
        with archive.open("lib/arm64-v8a/libonnxruntime.so") as stream:
            if digest_stream(stream) != expected_ort:
                raise ValueError("APK 中的 ONNX Runtime 与 Android AAR 中的 ARM64 库不一致。")
        with archive.open("lib/arm64-v8a/libaeginext_avc.so") as stream:
            if digest_stream(stream) != expected_avc:
                raise ValueError("APK 中的备用 AVC 编码器与本次本地构建不一致。")
        if archive.read("assets/Notices/OpenH264-LICENSE.txt") != expected_license:
            raise ValueError("OpenH264 许可与构建源码不一致。")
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
        for name in ["ONNXRuntime-LICENSE.txt", "ONNXRuntime-ThirdPartyNotices.txt"]:
            if not archive.getinfo("assets/KoumoriNotices/" + name).file_size:
                raise ValueError(f"APK 缺少许可声明：{name}")
