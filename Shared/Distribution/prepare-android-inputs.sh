#!/bin/bash
set -euo pipefail

export LC_ALL=C.UTF-8 LANGUAGE=en DOTNET_CLI_UI_LANGUAGE=en-US

if [[ $# != 2 || $1 != --output || -z $2 ]]; then
    printf '%s\n' 'Usage: Shared/Distribution/prepare-android-inputs.sh --output <build-input-directory>' >&2
    exit 2
fi
source "$(dirname -- "${BASH_SOURCE[0]}")/core-source.sh"
source "$mobile_distribution/koumori-model.sh"
fail() { printf 'Error: %s\n' "$1" >&2; exit 1; }

mkdir -p -- "$2"
output=$(cd -- "$2" && pwd -P)
"$mobile_distribution/prepare-core.sh" "$output"
resolve_mobile_core
source_root="$output/source"
staging=$(mktemp -d "$output/.model.XXXXXX")
trap 'rm -rf -- "$staging"' EXIT
prepare_koumori_model qnn
python3 -B "$mobile_distribution/prepare_android_qnn.py" --output "$output"
qnn_manifest="$output/Qnn/manifest.json"
ort_aar="$ort_package/runtimes/android/native/onnxruntime.aar"
[[ -f "$ort_aar" ]] || fail 'The ONNX Runtime package is missing its Android AAR.'
ort_android_sha=$(unzip -p "$ort_aar" jni/arm64-v8a/libonnxruntime.so | shasum -a 256 | awk '{print $1}') ||
    fail 'The ONNX Runtime Android AAR is missing its ARM64 native library.'
printf 'CoreCommit=%s\nCoreBuildPatchSHA256=%s\nKoumori=%s\nKoumoriManifestSHA256=%s\nKoumoriPatchSHA256=%s\nPreviewPatchSHA256=%s\nPreviewSourceSHA256=%s\nONNXRuntime=%s\nONNXRuntimeAndroidSHA256=%s\n' \
    "$source_commit" "$(shasum -a 256 "$build_patch" | awk '{print $1}')" "$koumori_version" "$koumori_manifest_sha" "$(shasum -a 256 "$koumori_patch" | awk '{print $1}')" \
    "$(shasum -a 256 "$preview_patch" | awk '{print $1}')" "$(shasum -a 256 "$preview_source" | awk '{print $1}')" \
    "$ort_version" "$ort_android_sha" > "$staging/build-info.txt"
printf 'QNNProvider=%s\nQNNRuntime=%s\nQNNManifestSHA256=%s\n' \
    "$(jq -er '.providerVersion' "$qnn_manifest")" "$(jq -er '.runtimeVersion' "$qnn_manifest")" \
    "$(shasum -a 256 "$qnn_manifest" | awk '{print $1}')" >> "$staging/build-info.txt"
if [[ -f "$staging/Koumori/Variants/qnn/variant.json" ]]; then
    printf 'KoumoriVariantManifestSHA256=%s\n' \
        "$(shasum -a 256 "$staging/Koumori/Variants/qnn/variant.json" | awk '{print $1}')" >> "$staging/build-info.txt"
fi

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
printf 'Prepared shared Android build inputs at %s\n' "$output"
