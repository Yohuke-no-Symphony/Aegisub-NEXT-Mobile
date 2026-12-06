#!/bin/bash
set -euo pipefail

if [[ $# != 2 || $1 != --output || -z $2 ]]; then
    printf '%s\n' '使用方式：Shared/Distribution/prepare-android-inputs.sh --output <构建输入目录>' >&2
    exit 2
fi
source "$(dirname -- "${BASH_SOURCE[0]}")/core-source.sh"
source "$mobile_distribution/koumori-model.sh"
fail() { printf '错误：%s\n' "$1" >&2; exit 1; }

mkdir -p -- "$2"
output=$(cd -- "$2" && pwd -P)
"$mobile_distribution/prepare-core.sh" "$output"
resolve_mobile_core
source_root="$output/source"
staging=$(mktemp -d "$output/.model.XXXXXX")
trap 'rm -rf -- "$staging"' EXIT
prepare_koumori_model
[[ -f "$ort_package/runtimes/android/native/onnxruntime.aar" ]] || fail 'ONNX Runtime 包缺少 Android 原生库。'
printf 'CoreCommit=%s\nCoreBuildPatchSHA256=%s\nKoumori=%s\nKoumoriManifestSHA256=%s\nKoumoriPatchSHA256=%s\nPreviewPatchSHA256=%s\nPreviewSourceSHA256=%s\nONNXRuntime=%s\n' \
    "$source_commit" "$(shasum -a 256 "$build_patch" | awk '{print $1}')" "$koumori_version" "$koumori_manifest_sha" "$(shasum -a 256 "$koumori_patch" | awk '{print $1}')" \
    "$(shasum -a 256 "$preview_patch" | awk '{print $1}')" "$(shasum -a 256 "$preview_source" | awk '{print $1}')" \
    "$ort_version" > "$staging/build-info.txt"

python3 - "$output" "$staging" <<'PY'
import fcntl
from pathlib import Path
import sys

output, staging = map(Path, sys.argv[1:])
with (output / ".assets.lock").open("a+") as lock:
    fcntl.flock(lock, fcntl.LOCK_EX)
    installed, replaced = [], []
    previous = staging / "previous"
    previous.mkdir()
    try:
        for name in ("Koumori", "KoumoriNotices", "build-info.txt"):
            destination = output / name
            if destination.exists():
                destination.rename(previous / name)
                replaced.append(name)
            (staging / name).rename(destination)
            installed.append(name)
    except OSError:
        for name in reversed(installed):
            (output / name).rename(staging / name)
        for name in replaced:
            (previous / name).rename(output / name)
        raise
PY
printf 'Android 共享构建输入已准备：%s\n' "$output"
