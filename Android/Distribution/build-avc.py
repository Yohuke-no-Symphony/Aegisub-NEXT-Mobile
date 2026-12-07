"""Build the offline AVC fallback from a pinned Cisco source release and the Android NDK."""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ANDROID = Path(__file__).resolve().parents[1]
COMMIT = "1bca62311e447fd9c39fc93de2c4b96cd5ce971c"
VERSION = "2.7.0"
SOURCE_SHA256 = "2238d3e5956ef0d288dd43842a0220015cf72c4327d98684e8bc47ffa7cf5308"
SOURCE_URL = f"https://codeload.github.com/cisco/openh264/tar.gz/{COMMIT}"
SHIM = ANDROID / "Media/Native/openh264_bridge.cpp"
LICENSE = ANDROID / "Media/Native/Notices/OpenH264-LICENSE.txt"


def digest(path):
    sha = hashlib.sha256()
    with path.open("rb") as data:
        for block in iter(lambda: data.read(1024 * 1024), b""):
            sha.update(block)
    return sha.hexdigest()


def locate_ndk(explicit):
    supplied = explicit or os.getenv("ANDROID_NDK_HOME") or os.getenv("ANDROID_NDK_ROOT")
    if supplied:
        candidates = [Path(supplied).expanduser()]
    else:
        sdk = Path(os.getenv("ANDROID_HOME") or os.getenv("ANDROID_SDK_ROOT") or Path.home() / "Library/Android/sdk")
        candidates = sorted((p for p in (sdk / "ndk").glob("*") if p.name.replace(".", "").isdigit()),
                            key=lambda p: tuple(map(int, p.name.split("."))), reverse=True)
    for ndk in candidates:
        for binary in ndk.glob("toolchains/llvm/prebuilt/*/bin/aarch64-linux-android29-clang++"):
            if binary.is_file() and (ndk / "source.properties").is_file():
                return ndk.resolve(), binary.parent.resolve()
    raise RuntimeError("Android NDK ARM64 toolchain not found. Install the NDK or set ANDROID_NDK_HOME.")


def source_archive(cache):
    archive = cache / f"openh264-{VERSION}.tar.gz"
    mirror = os.getenv("AEGINEXT_OPENH264_ARCHIVE")
    if mirror:
        archive = Path(mirror).expanduser()
    elif not archive.exists():
        with tempfile.TemporaryDirectory(dir=cache) as stage:
            downloaded = Path(stage) / "source.tar.gz"
            subprocess.run(["curl", "--proto", "=https", "--fail", "--location", "--retry", "2",
                            "--silent", "--show-error", SOURCE_URL, "--output", downloaded], check=True)
            if digest(downloaded) != SOURCE_SHA256:
                raise RuntimeError("The downloaded OpenH264 archive does not match the pinned SHA-256 checksum.")
            downloaded.replace(archive)
            return archive
    if digest(archive) != SOURCE_SHA256:
        raise RuntimeError(f"SHA-256 checksum mismatch for {archive}. Use the official OpenH264 source archive.")
    return archive.resolve()


def static_library(cache, ndk):
    build = cache / ("source-" + COMMIT + "-" + digest(ndk / "source.properties")[:16])
    library = build / "libopenh264.a"
    if library.is_file():
        return build
    archive = source_archive(cache)
    with tempfile.TemporaryDirectory(dir=cache) as stage, tempfile.TemporaryDirectory() as aliases:
        subprocess.run(["tar", "-xzf", archive, "-C", stage], check=True)
        source = Path(stage) / f"openh264-{COMMIT}"
        if digest(source / "LICENSE") != digest(LICENSE):
            raise RuntimeError("The bundled OpenH264 license does not match the upstream source archive.")
        ndk_alias = Path(aliases) / "ndk"
        ndk_alias.symlink_to(ndk, target_is_directory=True)
        subprocess.run(["make", "-j" + str(min(os.cpu_count() or 1, 8)), "OS=android", "ARCH=arm64",
                        f"NDKROOT={ndk_alias}", "NDKLEVEL=29", "TARGET=android-29", "libopenh264.a"], cwd=source, check=True)
        # Keep only the compiled archive and the public API needed for relinking the app bridge.
        result = Path(stage) / "result"
        (result / "codec").mkdir(parents=True)
        shutil.copytree(source / "codec/api", result / "codec/api")
        (source / "libopenh264.a").replace(result / "libopenh264.a")
        result.rename(build)
    return build


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--ndk")
    parser.add_argument("--output", type=Path, default=ANDROID / "build/openh264")
    args = parser.parse_args()
    cache = args.output.resolve()
    cache.mkdir(parents=True, exist_ok=True)
    ndk, tools = locate_ndk(args.ndk)
    with (cache / ".build.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        library = cache / "arm64-v8a/libaeginext_avc.so"
        stamp = cache / "build-info.json"
        inputs = dict(version=VERSION, commit=COMMIT, sourceSHA256=SOURCE_SHA256, bridgeSHA256=digest(SHIM),
                      scriptSHA256=digest(Path(__file__)), ndk=(ndk / "source.properties").read_text().strip())
        if stamp.is_file() and library.is_file() and json.loads(stamp.read_text()) == dict(inputs, librarySHA256=digest(library)):
            return
        source = static_library(cache, ndk)
        library.parent.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(dir=cache) as stage:
            built = Path(stage) / library.name
            subprocess.run([tools / "aarch64-linux-android29-clang++", "-std=c++17", "-O2", "-fPIC", "-fexceptions",
                            "-fvisibility=hidden", "-shared", "-static-libstdc++", "-Wl,--exclude-libs,ALL",
                            "-Wl,--no-undefined", "-Wl,-z,max-page-size=16384", "-Wl,-soname,libaeginext_avc.so",
                            "-Wl,--build-id=sha1", "-I" + str(source / "codec/api"), SHIM, source / "libopenh264.a",
                            "-lm", "-o", built], check=True)
            subprocess.run([tools / "llvm-strip", "--strip-unneeded", built], check=True)
            metadata = Path(stage) / stamp.name
            metadata.write_text(json.dumps(dict(inputs, librarySHA256=digest(built)), indent=2) + "\n")
            built.replace(library)
            metadata.replace(stamp)


if __name__ == "__main__":
    os.environ.update(LC_ALL="C.UTF-8", LANGUAGE="en")
    try:
        main()
    except (OSError, ValueError, RuntimeError, subprocess.CalledProcessError) as error:
        sys.exit(f"OpenH264 build failed: {error}")
