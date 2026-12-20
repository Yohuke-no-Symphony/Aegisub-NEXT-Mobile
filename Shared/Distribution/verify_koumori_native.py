"""Validate every file and the canonical digest of a compiled Koumori encoder."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import sys


def require_directory(path: Path) -> None:
    if not stat.S_ISDIR(path.lstat().st_mode):
        raise ValueError(f"Expected a regular directory: {path}")


def open_regular(path: Path):
    fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    try:
        if not stat.S_ISREG(os.fstat(fd).st_mode):
            raise ValueError(f"Expected a regular file: {path}")
        return os.fdopen(fd, "rb")
    except BaseException:
        os.close(fd)
        raise


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"Duplicate manifest key: {key}")
        result[key] = value
    return result


def read_manifest(path: Path) -> dict:
    with open_regular(path) as stream:
        value = json.loads(stream.read().decode("utf-8"), object_pairs_hook=unique_object)
    if not isinstance(value, dict):
        raise ValueError(f"Expected a JSON object: {path}")
    return value


def validate_path(relative: str) -> None:
    if (not isinstance(relative, str) or "\\" in relative or any(ord(char) < 32 for char in relative)
            or any(part in ("", ".", "..") for part in relative.split("/"))):
        raise ValueError(f"Invalid relative POSIX path: {relative!r}")
    relative.encode("utf-8")


def validate_sha(digest: str) -> None:
    if not isinstance(digest, str) or not re.fullmatch(r"[0-9a-f]{64}", digest):
        raise ValueError(f"Invalid lowercase SHA-256 digest: {digest!r}")


def file_digest(path: Path) -> str:
    digest = hashlib.sha256()
    with open_regular(path) as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def tree_files(root: Path) -> dict[str, str]:
    require_directory(root)
    files = {}

    def visit(directory: Path) -> None:
        with os.scandir(directory) as entries:
            for entry in entries:
                path = Path(entry.path)
                relative = path.relative_to(root).as_posix()
                validate_path(relative)
                mode = entry.stat(follow_symlinks=False).st_mode
                if stat.S_ISDIR(mode):
                    visit(path)
                elif stat.S_ISREG(mode):
                    files[relative] = file_digest(path)
                else:
                    raise ValueError(f"Unsupported encoder tree entry: {relative}")

    visit(root)
    return files


def root_digest(files: dict[str, str]) -> str:
    digest = hashlib.sha256()
    for path in sorted(files, key=lambda name: name.encode("utf-8")):
        digest.update(path.encode("utf-8") + b"\0" + files[path].encode("ascii") + b"\n")
    return digest.hexdigest()


def verify(model: Path, variant: Path, *, allow_candidate: bool = False) -> None:
    require_directory(model)
    require_directory(variant.parent)
    require_directory(variant)
    base = read_manifest(model / "manifest.json")
    manifest = read_manifest(variant / "variant.json")
    if (type(manifest.get("schemaVersion")) is not int or manifest["schemaVersion"] != 1
            or manifest.get("backend") != "coreml-native"
            or manifest.get("precision") not in ("fp16", "mixed-fp16")
            or manifest.get("encoderFile") != "encoder.mlmodelc"):
        raise ValueError("Invalid native Core ML variant contract.")
    if (not isinstance(manifest.get("baseModelId"), str) or not manifest["baseModelId"]
            or manifest["baseModelId"] != base.get("modelId")
            or manifest.get("baseEncoderSha256") != base.get("encoderSha256")):
        raise ValueError("Native Core ML variant does not correspond to the base model.")
    validate_sha(manifest.get("baseEncoderSha256"))
    status = manifest.get("validationStatus")
    if status != "passed" and not (allow_candidate and status == "candidate"):
        raise ValueError("Native Core ML variant requires passed validation.")
    files = manifest.get("files")
    if not isinstance(files, dict) or not files:
        raise ValueError("Native Core ML variant requires a nonempty files manifest.")
    for relative, expected in files.items():
        validate_path(relative)
        validate_sha(expected)
    validate_sha(manifest.get("encoderSha256"))
    actual = tree_files(variant / "encoder.mlmodelc")
    if actual.keys() != files.keys():
        raise ValueError(f"Native Core ML file set mismatch: missing={sorted(files.keys() - actual.keys())}, "
                         f"unexpected={sorted(actual.keys() - files.keys())}")
    for path, expected in files.items():
        if actual[path] != expected:
            raise ValueError(f"Native Core ML file checksum mismatch: {path}")
    if root_digest(actual) != manifest["encoderSha256"]:
        raise ValueError("Native Core ML encoder root checksum mismatch.")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("model", type=Path)
    parser.add_argument("variant", type=Path)
    parser.add_argument("--allow-candidate", action="store_true")
    args = parser.parse_args()
    try:
        verify(args.model, args.variant, allow_candidate=args.allow_candidate)
    except (OSError, ValueError, UnicodeError) as error:
        print(f"Native Core ML verification failed: {error}", file=sys.stderr)
        sys.exit(1)


if __name__ == "__main__":
    main()
