#!/bin/bash
set -euo pipefail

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
使用方式
  ./Distribution/build-core.sh [--configuration Debug|Release] [--core-source PATH]

--core-source PATH   开发时使用指定的桌面仓库，默认使用 Shared/Vendor/AegiNext
--require-pinned    发布构建，从父仓锁定的子模块提交提取源码
--shared-renderer   使用共享 Skia/HarfBuzz 渲染（默认）
--system-renderer   使用系统渲染，核心产物位于 build/NativeCore/<配置>/
默认产物            build/NativeCore/<配置>-SharedRenderer/AegiNextEngine.xcframework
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
        *) fail "未知参数 $1。用 --help 查看支持的选项。" ;;
    esac
done

validate_configuration "$configuration"
if $require_pinned && [[ -n $source_override ]]; then
    fail '归档只能从已锁定的子模块构建。'
fi
prepare_xcode
cd -- "$project_root"

engine_project="$project_root/NativeCore/$engine_name.csproj"
header="$project_root/NativeCore/include/$engine_name.h"
[[ -f $engine_project && -f $header ]] || fail '缺少核心桥接工程或公共 C 头文件。'

resolve_mobile_core "$source_override"

dotnet_version=$(dotnet --version) || fail '无法加载 global.json 锁定的 .NET SDK。'
expected_sdk=$(plutil -extract sdk.version raw -o - "$mobile_root/global.json")
[[ $dotnet_version == "$expected_sdk" ]] || fail "需使用 .NET SDK $expected_sdk。"
xcode_version=$(xcodebuild -version | paste -sd ' ' -)

output_configuration=$configuration
if $shared_renderer; then output_configuration="$configuration-SharedRenderer"; fi
configuration_dir="$project_root/build/NativeCore/$output_configuration"
output="$configuration_dir/$engine_name.xcframework"
lock="$configuration_dir/.build.lock"
mkdir -p -- "$configuration_dir"
mkdir -- "$lock" || fail "同一配置正在构建：$configuration"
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
    local reported_platform install_name
    local slice_install_name="@rpath/$engine_name.framework/$engine_name"
    local ort_slice=ios-arm64
    if [[ $platform == IOSSIMULATOR ]]; then ort_slice=ios-arm64_x86_64-simulator; fi

    AegiNextBuildRoot="$slice_dir/dotnet" \
    CustomAfterDirectoryBuildProps="$mobile_distribution/IsolatedCoreArtifacts.props" \
    AegiNextSourceRoot="$source_root" AegiNextRepositoryRoot="$source_repository" \
    AegiNextOrtLibrary="$staging/ort/onnxruntime.xcframework/$ort_slice/onnxruntime.framework/onnxruntime" \
    AegiNextSharedRenderer="$shared_renderer" AegiNextRendererAssetsRoot="$renderer_assets" \
    AppleMinOSVersion=26.0 SharedLibraryInstallName="$slice_install_name" \
        dotnet publish "$engine_project" -r "$runtime" -c "$configuration" -o "$publish_dir" -m:1 --disable-build-servers

    [[ -f "$publish_dir/$engine_name.dylib" ]] || fail "Native AOT 未生成 $runtime 动态库。"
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

    [[ $(xcrun lipo -archs "$binary") == arm64 ]] || fail "$runtime 需要 arm64 产物。"
    reported_platform=$(xcrun vtool -show-build "$binary" | awk '$1 == "platform" { print $2 }')
    [[ $reported_platform == "$platform" ]] || fail "$runtime 平台标记错误：$reported_platform"
    install_name=$(xcrun otool -D "$binary" | sed -n '2p')
    [[ $install_name == "$slice_install_name" ]] || fail "$runtime install name 错误：$install_name"

    xcrun nm -gjU "$binary" | LC_ALL=C sort -u > "$slice_dir/exported-symbols"
    sed -nE 's/.*[^[:alnum:]_](aegnext_[[:alnum:]_]+)[[:space:]]*\(.*/_\1/p' "$header" |
        LC_ALL=C sort -u > "$slice_dir/header-symbols"
    [[ -s "$slice_dir/header-symbols" ]] || fail 'C 头文件没有声明桥接函数。'
    if [[ -n $(comm -23 "$slice_dir/header-symbols" "$slice_dir/exported-symbols") ]]; then
        comm -23 "$slice_dir/header-symbols" "$slice_dir/exported-symbols" >&2
        fail "$runtime 缺少头文件声明的桥接符号。"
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
    fail 'XCFramework 需要同时包含设备和模拟器 arm64 切片。'

printf 'CoreCommit=%s\nCoreStatus=%s\nCorePatchSHA256=%s\nDotnet=%s\nXcode=%s\nConfiguration=%s\n' \
    "$source_commit" "$source_status" "$patch_sha" "$dotnet_version" "$xcode_version" "$configuration" > "$staging/build-info.txt"

printf 'Koumori=%s\nKoumoriManifestSHA256=%s\nKoumoriPatchSHA256=%s\nONNXRuntime=%s\n' \
    "$koumori_version" "$koumori_manifest_sha" "$(shasum -a 256 "$koumori_patch" | awk '{print $1}')" "$ort_version" >> "$staging/build-info.txt"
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
printf '共享核心已生成：%s\n' "$output"
