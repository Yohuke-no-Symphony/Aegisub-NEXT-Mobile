#!/bin/bash
set -euo pipefail

export LC_ALL=C.UTF-8 LANGUAGE=en DOTNET_CLI_UI_LANGUAGE=en-US

source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
source "$project_root/../Shared/Distribution/core-source.sh"
source "$(dirname -- "${BASH_SOURCE[0]}")/renderer-assets.sh"
source "$(dirname -- "${BASH_SOURCE[0]}")/koumori-assets.sh"

configuration=Debug
source_override=''
require_pinned=false
shared_renderer=true

usage() {
    cat <<'HELP'
Usage
  ./Apple/Distribution/build-core.sh [--configuration Debug|Release] [--core-source PATH]

--core-source PATH   Use a desktop checkout for development (default: Shared/Vendor/AegiNext).
--require-pinned     Build from the submodule commit pinned by the mobile repository.
--shared-renderer    Use the shared Skia/HarfBuzz renderer (default).
--system-renderer    Use the system renderer and write output to Apple/build/NativeCore/<configuration>/.
Default output       Apple/build/NativeCore/<configuration>-SharedRenderer/AegiNextEngine.xcframework
HELP
}

while (( $# )); do
    case $1 in
        --configuration) require_value "$@"; configuration=$2; shift 2 ;;
        --core-source) require_value "$@"; source_override=$2; shift 2 ;;
        --require-pinned) require_pinned=true; shift ;;
        --shared-renderer) shared_renderer=true; shift ;;
        --system-renderer) shared_renderer=false; shift ;;
        -h|--help) usage; exit 0 ;;
        *) fail "Unknown argument '$1'. Run with --help to see the available options." ;;
    esac
done

validate_configuration "$configuration"
if $require_pinned && [[ -n $source_override ]]; then
    fail 'Archives must be built from the pinned submodule commit.'
fi
prepare_xcode
cd -- "$project_root"

engine_project="$project_root/NativeCore/$engine_name.csproj"
header="$project_root/NativeCore/include/$engine_name.h"
[[ -f $engine_project && -f $header ]] || fail 'The native core bridge project or its public C header is missing.'

resolve_mobile_core "$source_override"

dotnet_version=$(dotnet --version) || fail 'Could not load the .NET SDK pinned in global.json.'
expected_sdk=$(plutil -extract sdk.version raw -o - "$mobile_root/global.json")
[[ $dotnet_version == "$expected_sdk" ]] || fail ".NET SDK $expected_sdk is required. Found $dotnet_version."
xcode_version=$(xcodebuild -version | paste -sd ' ' -)
bridge_sha=$(mobile_bridge_sha256)

output_configuration=$configuration
if $shared_renderer; then output_configuration="$configuration-SharedRenderer"; fi
configuration_dir="$project_root/build/NativeCore/$output_configuration"
output="$configuration_dir/$engine_name.xcframework"
lock="$configuration_dir/.build.lock"
mkdir -p -- "$configuration_dir"
mkdir -- "$lock" || fail "A core build is already running for $output_configuration."
staging=''
installed=false
installed_items=()

cleanup() {
    if [[ -n $staging ]]; then
        if ! $installed && [[ -d "$staging/previous" ]]; then
            if (( ${#installed_items[@]} != 0 )); then
                for item in "${installed_items[@]}"; do rm -rf -- "$configuration_dir/$item"; done
            fi
            for previous in "$staging/previous/"*; do
                if [[ -e $previous || -L $previous ]]; then mv -- "$previous" "$configuration_dir/"; fi
            done
        fi
        rm -rf -- "$staging"
    fi
    rmdir -- "$lock"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
staging=$(mktemp -d "$configuration_dir/.build.XXXXXX")
patch_sha=none

source_root="$staging/source"
prepare_mobile_core_source "$source_root" "$source_override" "$shared_renderer"
prepare_koumori_assets
cp "$mobile_distribution"/Speech/Notices/*.txt "$staging/KoumoriNotices/"

renderer_assets=''
if $shared_renderer; then
    renderer_assets="$staging/renderer-assets"
    restore_renderer_assets "$renderer_assets"
fi

# Build outputs for the referenced desktop projects stay in the staging directory.
build_slice() {
    local runtime=$1 platform=$2 platform_name=$3
    local slice_dir="$staging/$runtime"
    local publish_dir="$slice_dir/publish"
    local framework="$slice_dir/$engine_name.framework"
    local symbols="$framework.dSYM"
    local binary="$framework/$engine_name"
    local reported_platform install_name missing_symbols
    local slice_install_name="@rpath/$engine_name.framework/$engine_name"
    local ort_slice=ios-arm64
    if [[ $platform == IOSSIMULATOR ]]; then ort_slice=ios-arm64_x86_64-simulator; fi

    python3 "$mobile_distribution/Speech/build.py" "$runtime"
    AegiNextSpeechRoot="$mobile_root/Shared/build/Speech/$runtime" \
    AegiNextBuildRoot="$slice_dir/dotnet" \
    CustomAfterDirectoryBuildProps="$mobile_distribution/IsolatedCoreArtifacts.props" \
    AegiNextSourceRoot="$source_root" AegiNextRepositoryRoot="$source_repository" \
    AegiNextOrtLibrary="$staging/ort/onnxruntime.xcframework/$ort_slice/onnxruntime.framework/onnxruntime" \
    AegiNextSharedRenderer="$shared_renderer" AegiNextRendererAssetsRoot="$renderer_assets" \
    AppleMinOSVersion=26.0 SharedLibraryInstallName="$slice_install_name" \
        dotnet publish "$engine_project" -r "$runtime" -c "$configuration" -o "$publish_dir" -m:1 --disable-build-servers

    [[ -f "$publish_dir/$engine_name.dylib" ]] || fail "Native AOT did not produce a dynamic library for $runtime."
    mkdir -p -- "$framework/Headers" "$framework/Modules"
    cp -- "$publish_dir/$engine_name.dylib" "$binary"
    cp -- "$header" "$framework/Headers/$engine_name.h"
    printf 'framework module %s {\n    umbrella header "%s.h"\n    export *\n}\n' "$engine_name" "$engine_name" > "$framework/Modules/module.modulemap"

    local plist="$framework/Info.plist"
    plutil -create xml1 "$plist"
    plutil -insert CFBundleIdentifier -string 'org.aeginext.mobile.engine' "$plist"
    plutil -insert CFBundleName -string "$engine_name" "$plist"
    plutil -insert CFBundleExecutable -string "$engine_name" "$plist"
    plutil -insert CFBundlePackageType -string FMWK "$plist"
    plutil -insert CFBundleInfoDictionaryVersion -string '6.0' "$plist"
    plutil -insert CFBundleVersion -string '1' "$plist"
    plutil -insert CFBundleShortVersionString -string '1.0' "$plist"
    plutil -insert MinimumOSVersion -string '26.0' "$plist"
    plutil -insert CFBundleSupportedPlatforms -array "$plist"
    plutil -insert CFBundleSupportedPlatforms.0 -string "$platform_name" "$plist"

    [[ $(xcrun lipo -archs "$binary") == arm64 ]] || fail "$runtime requires an arm64 binary."
    reported_platform=$(xcrun vtool -show-build "$binary" | awk '$1 == "platform" { print $2 }')
    [[ $reported_platform == "$platform" ]] || fail "Expected platform $platform for $runtime, found '$reported_platform'."
    install_name=$(xcrun otool -D "$binary" | sed -n '2p')
    [[ $install_name == "$slice_install_name" ]] || fail "Expected install name $slice_install_name for $runtime, found '$install_name'."

    xcrun nm -gjU "$binary" | LC_ALL=C sort -u > "$slice_dir/exported-symbols"
    sed -nE 's/.*[^[:alnum:]_](aegnext_[[:alnum:]_]+)[[:space:]]*\(.*/_\1/p' "$header" |
        LC_ALL=C sort -u > "$slice_dir/header-symbols"
    [[ -s "$slice_dir/header-symbols" ]] || fail 'The C header declares no bridge functions.'
    missing_symbols=$(LC_ALL=C comm -23 "$slice_dir/header-symbols" "$slice_dir/exported-symbols") ||
        fail "Could not compare bridge symbols for $runtime."
    if [[ -n $missing_symbols ]]; then
        printf '%s\n' "$missing_symbols" >&2
        fail "$runtime is missing bridge symbols declared in the C header."
    fi

    if [[ -d "$publish_dir/$engine_name.dylib.dSYM" ]]; then
        cp -R -- "$publish_dir/$engine_name.dylib.dSYM" "$symbols"
    else
        xcrun dsymutil "$binary" -o "$symbols"
    fi
    verify_uuid_match "$binary" "$symbols"
}

build_slice ios-arm64 IOS iPhoneOS
build_slice iossimulator-arm64 IOSSIMULATOR iPhoneSimulator
xcodebuild -create-xcframework \
    -framework "$staging/ios-arm64/$engine_name.framework" \
    -debug-symbols "$staging/ios-arm64/$engine_name.framework.dSYM" \
    -framework "$staging/iossimulator-arm64/$engine_name.framework" \
    -debug-symbols "$staging/iossimulator-arm64/$engine_name.framework.dSYM" \
    -output "$staging/$engine_name.xcframework"

[[ -f "$staging/$engine_name.xcframework/ios-arm64/$engine_name.framework/$engine_name" &&
   -f "$staging/$engine_name.xcframework/ios-arm64-simulator/$engine_name.framework/$engine_name" ]] ||
    fail 'The XCFramework must contain arm64 slices for both iOS devices and simulators.'

[[ $(mobile_bridge_sha256) == "$bridge_sha" ]] || fail 'Mobile engine sources changed during the build. Run Distribution/build-core.sh again.'
printf 'CoreCommit=%s\nCoreStatus=%s\nCorePatchSHA256=%s\nMobileBridgeSHA256=%s\nDotnet=%s\nXcode=%s\nConfiguration=%s\n' \
    "$source_commit" "$source_status" "$patch_sha" "$bridge_sha" "$dotnet_version" "$xcode_version" "$configuration" > "$staging/build-info.txt"

printf 'Koumori=%s\nKoumoriManifestSHA256=%s\nKoumoriPatchSHA256=%s\nONNXRuntime=%s\n' \
    "$koumori_version" "$koumori_manifest_sha" "$(shasum -a 256 "$koumori_patch" | awk '{print $1}')" "$ort_version" >> "$staging/build-info.txt"
for backend in "${apple_koumori_backends[@]}"; do
    variant="$staging/Koumori/Variants/$backend/variant.json"
    if [[ -f $variant ]]; then
        printf '%s=%s\n' "$(apple_koumori_variant_key "$backend")" \
            "$(shasum -a 256 "$variant" | awk '{print $1}')" >> "$staging/build-info.txt"
    fi
done
deliverables=("$engine_name.xcframework" build-info.txt Koumori KoumoriNotices)
if $shared_renderer; then
    printf 'SkiaSharp=%s\nHarfBuzzSharp=%s\nPreviewPatchSHA256=%s\nPreviewSourceSHA256=%s\n' \
        "$skia_renderer_version" "$harfbuzz_renderer_version" "$(shasum -a 256 "$preview_patch" | awk '{print $1}')" \
        "$(shasum -a 256 "$preview_source" | awk '{print $1}')" >> "$staging/build-info.txt"
    for framework in "${renderer_framework_names[@]}"; do deliverables+=("$framework.xcframework"); done
fi
mkdir -- "$staging/previous"
for deliverable in "${deliverables[@]}"; do
    if [[ -e "$configuration_dir/$deliverable" || -L "$configuration_dir/$deliverable" ]]; then
        mv -- "$configuration_dir/$deliverable" "$staging/previous/"
    fi
done
for deliverable in "${deliverables[@]}"; do
    installed_items+=("$deliverable")
    mv -- "$staging/$deliverable" "$configuration_dir/"
done
installed=true
printf 'Built the shared core at %s\n' "$output"
