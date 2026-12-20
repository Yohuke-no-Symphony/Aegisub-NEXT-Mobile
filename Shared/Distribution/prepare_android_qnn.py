"""Prepare the pinned Qualcomm Android QNN EP and runtime libraries for app builds."""
import argparse
from contextlib import ExitStack
import fcntl
import json
import os
from pathlib import Path
import shutil
import tempfile
from urllib.request import urlopen
import zipfile

from android_native import digest_stream, verify_qnn_library


DISTRIBUTION = Path(__file__).resolve().parent
LOCK_FILE = DISTRIBUTION / "QnnRuntimeInputs.json"
DEFAULT_DOWNLOADS = DISTRIBUTION.parents[1] / "Android/build/qnn-downloads"


def file_digest(path):
    with path.open("rb") as stream:
        return digest_stream(stream)


def valid_file(path, expected):
    return path.is_file() and not path.is_symlink() and file_digest(path) == expected


def valid_install(path, manifest, inputs):
    if not path.is_dir() or path.is_symlink():
        return False
    manifest_path = path / "manifest.json"
    if not manifest_path.is_file() or manifest_path.is_symlink() or manifest_path.read_bytes() != manifest:
        return False
    for folder, records in (("arm64-v8a", inputs["libraries"]), ("Notices", inputs["notices"])):
        directory = path / folder
        if not directory.is_dir() or directory.is_symlink() or {item.name for item in directory.iterdir()} != set(records):
            return False
        if any(not valid_file(directory / name, record["sha256"]) for name, record in records.items()):
            return False
    return True


def download(cache, name, record):
    path = cache / name
    if valid_file(path, record["sha256"]):
        return path
    with tempfile.NamedTemporaryFile(dir=cache, prefix=f".{name}.", delete=False) as incomplete:
        temporary = Path(incomplete.name)
        try:
            with urlopen(record["url"], timeout=120) as response:
                if not response.geturl().startswith("https://"):
                    raise ValueError(f"QNN 下载未使用 HTTPS：{name}")
                shutil.copyfileobj(response, incomplete)
            incomplete.close()
            if not valid_file(temporary, record["sha256"]):
                raise ValueError(f"QNN 下载文件 SHA-256 不一致：{name}")
            temporary.replace(path)
        finally:
            temporary.unlink(missing_ok=True)
    return path


def extract_member(archive, member, destination, checksum):
    with archive.open(member) as source, destination.open("wb") as target:
        shutil.copyfileobj(source, target)
    if not valid_file(destination, checksum):
        raise ValueError(f"QNN 原生输入 SHA-256 不一致：{member}")


def populate(stage, downloads, manifest, inputs):
    native_directory = stage / "arm64-v8a"
    notice_directory = stage / "Notices"
    native_directory.mkdir(parents=True)
    notice_directory.mkdir()
    with ExitStack() as stack:
        archives = {
            name: stack.enter_context(zipfile.ZipFile(path))
            for name, path in downloads.items() if name.endswith(".aar")
        }
        for archive_name, archive in archives.items():
            entries = [name for name in archive.namelist() if name.startswith("jni/") and name.endswith(".so")]
            expected = {
                "jni/arm64-v8a/" + name for name, record in inputs["libraries"].items()
                if record["archive"] == archive_name
            }
            if len(entries) != len(expected) or set(entries) != expected:
                raise ValueError(f"QNN AAR 中原生库列表与固定清单不一致：{archive_name}")
        for name, record in inputs["libraries"].items():
            destination = native_directory / name
            extract_member(archives[record["archive"]], "jni/arm64-v8a/" + name, destination, record["sha256"])
            with destination.open("rb") as stream:
                verify_qnn_library(stream, name, record["architecture"])
        for name, record in inputs["notices"].items():
            destination = notice_directory / name
            if "archive" in record:
                extract_member(archives[record["archive"]], record["entry"], destination, record["sha256"])
            else:
                shutil.copyfile(downloads[record["download"]], destination)
                if not valid_file(destination, record["sha256"]):
                    raise ValueError(f"QNN 许可证 SHA-256 不一致：{name}")
    (stage / "manifest.json").write_bytes(manifest)


def prepare(output, cache):
    manifest = LOCK_FILE.read_bytes()
    inputs = json.loads(manifest)
    if inputs.get("schemaVersion") != 1:
        raise ValueError("不支持的 QNN 原生输入清单版本。")
    output.mkdir(parents=True, exist_ok=True)
    destination = output / "Qnn"
    with (output / ".qnn-inputs.lock").open("a+") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if valid_install(destination, manifest, inputs):
            return
        cache.mkdir(parents=True, exist_ok=True)
        downloads = {name: download(cache, name, record) for name, record in inputs["downloads"].items()}
        with tempfile.TemporaryDirectory(dir=output, prefix=".qnn.") as temporary:
            stage = Path(temporary) / "inputs"
            populate(stage, downloads, manifest, inputs)
            previous = Path(temporary) / "previous"
            if destination.exists() or destination.is_symlink():
                destination.rename(previous)
            try:
                stage.rename(destination)
            except OSError:
                if previous.exists() or previous.is_symlink():
                    previous.rename(destination)
                raise
    print(f"Prepared Android QNN EP {inputs['providerVersion']} and runtime {inputs['runtimeVersion']} at {destination}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--downloads", type=Path,
                        default=Path(os.environ.get("AEGINEXT_QNN_DOWNLOAD_DIR", DEFAULT_DOWNLOADS)))
    arguments = parser.parse_args()
    prepare(arguments.output.resolve(), arguments.downloads.expanduser().resolve())


if __name__ == "__main__":
    main()
