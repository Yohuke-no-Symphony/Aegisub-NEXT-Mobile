#!/bin/bash
set -euo pipefail

source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
source "$(dirname -- "${BASH_SOURCE[0]}")/koumori-assets.sh"

version=''
build_number=''
team=''
bundle_id=''
ipa_method=''
allow_updates=false
shared_renderer=true

usage() {
    cat <<'HELP'
使用方式
  ./Distribution/archive.sh --version X.Y.Z --build N --team TEAM_ID --bundle-id ID [选项]

--ipa debugging|release-testing       导出本地 IPA（开发安装或注册设备分发）
--allow-provisioning-updates          显式允许 Xcode 更新签名配置
--shared-renderer                     使用共享 Skia/HarfBuzz 渲染（默认）
--system-renderer                     使用系统渲染
产物                                  Artifacts/<版本>/<构建号>/
已有归档时，可使用相同参数并加 --ipa 完成本地导出。
HELP
}

while (( $# )); do
    case $1 in
        --version) require_value "$@"; version=$2; shift 2 ;;
        --build) require_value "$@"; build_number=$2; shift 2 ;;
        --team) require_value "$@"; team=$2; shift 2 ;;
        --bundle-id) require_value "$@"; bundle_id=$2; shift 2 ;;
        --ipa) require_value "$@"; ipa_method=$2; shift 2 ;;
        --allow-provisioning-updates) allow_updates=true; shift ;;
        --shared-renderer) shared_renderer=true; shift ;;
        --system-renderer) shared_renderer=false; shift ;;
        -h|--help) usage; exit 0 ;;
        *) fail "未知参数 $1。用 --help 查看支持的选项。" ;;
    esac
done

[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || fail '--version 必须为三段数字，例如 1.0.0。'
[[ $build_number =~ ^[1-9][0-9]*$ ]] || fail '--build 必须为正整数。'
validate_signing "$team" "$bundle_id"
case $ipa_method in
    ''|debugging|release-testing) ;;
    *) fail '--ipa 必须为 debugging 或 release-testing。' ;;
esac

prepare_xcode
[[ -d $project_file ]] || fail "找不到 Xcode 工程：$project_file"
version_dir="$project_root/Artifacts/$version"
artifact_dir="$version_dir/$build_number"
lock="$version_dir/.$build_number.lock"
mkdir -p -- "$version_dir"
mkdir -- "$lock" || fail "同一版本和构建号正在归档：$artifact_dir"
staging=''
archive_build_lock=''

cleanup() {
    if [[ -n $staging ]]; then rm -rf -- "$staging"; fi
    if [[ -n $archive_build_lock ]]; then rmdir -- "$archive_build_lock"; fi
    rmdir -- "$lock"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

staging=$(mktemp -d "$version_dir/.archive.XXXXXX")
publish="$staging/publish"
engine_configuration=Release
renderer_setting=NO
core_arguments=(--configuration Release --require-pinned)
if $shared_renderer; then
    core_arguments+=(--shared-renderer)
    engine_configuration=Release-SharedRenderer
    renderer_setting=YES
else
    core_arguments+=(--system-renderer)
fi
engine_build="$project_root/build/NativeCore/$engine_configuration"
signing_arguments=()
if $allow_updates; then signing_arguments+=(-allowProvisioningUpdates); fi
new_archive=true

if [[ -e $artifact_dir || -L $artifact_dir ]]; then
    [[ -n $ipa_method && -d $artifact_dir && ! -L $artifact_dir ]] ||
        fail "归档已存在：$artifact_dir"
    [[ ! -e "$artifact_dir/$project_name.ipa" && ! -L "$artifact_dir/$project_name.ipa" ]] ||
        fail "IPA 已存在：$artifact_dir/$project_name.ipa"
    archive="$artifact_dir/$project_name.xcarchive"
    [[ -d $archive && ! -L $archive ]] || fail "没有可复用的归档：$archive"
    new_archive=false
else
    archive="$publish/$project_name.xcarchive"
    mkdir -- "$publish"
    "$project_root/Distribution/build-core.sh" "${core_arguments[@]}"
    cp -- "$engine_build/build-info.txt" "$publish/build-info.txt"
    arguments=(-project "$project_file" -scheme "$project_name" -configuration Release
        -destination 'generic/platform=iOS' -derivedDataPath "$staging/DerivedData"
        -archivePath "$archive" -resultBundlePath "$publish/Archive.xcresult"
        "MARKETING_VERSION=$version" "CURRENT_PROJECT_VERSION=$build_number"
        "DEVELOPMENT_TEAM=$team" "AEGINEXT_BUNDLE_IDENTIFIER=$bundle_id" CODE_SIGN_STYLE=Automatic
        "AEGINEXT_NATIVE_DIR=$engine_build" "AEGINEXT_SHARED_RENDERER=$renderer_setting")
    if (( ${#signing_arguments[@]} != 0 )); then arguments+=("${signing_arguments[@]}"); fi
    lock_dir="$project_root/build/XcodeLocks"
    mkdir -p -- "$lock_dir"
    mkdir -- "$lock_dir/archive.lock" || fail '另一份 Xcode 归档正在生成。'
    archive_build_lock="$lock_dir/archive.lock"
    xcodebuild "${arguments[@]}" archive ||
        fail 'Xcode 归档失败，请检查上述构建和签名输出。'
    rmdir -- "$archive_build_lock"
    archive_build_lock=''
fi

relative=$(plist_value "$archive/Info.plist" ApplicationProperties.ApplicationPath) ||
    fail '无法读取 Xcode 归档中的应用路径。'
[[ $relative == "Applications/$project_name.app" ]] ||
    fail "Xcode 归档使用了意外的应用路径：$relative"
app="$archive/Products/$relative"
app_info="$app/Info.plist"
[[ $(plist_value "$app_info" CFBundleIdentifier) == "$bundle_id" ]] || fail '归档的应用标识验证失败。'
[[ $(plist_value "$app_info" CFBundleShortVersionString) == "$version" ]] || fail '归档的应用版本验证失败。'
[[ $(plist_value "$app_info" CFBundleVersion) == "$build_number" ]] || fail '归档的构建号验证失败。'
[[ $(plist_value "$app_info" DTPlatformName) == iphoneos ]] || fail '归档缺少 iOS 设备平台标识。'
[[ $(plist_value "$app_info" MinimumOSVersion) == 26.0 ]] || fail '归档需要保持 iOS 26.0 最低版本。'

framework="$app/Frameworks/$engine_name.framework"
verify_device_binary "$app/$project_name"
verify_device_binary "$framework/$engine_name"
codesign --verify --strict "$framework"
if $new_archive || grep -q '^KoumoriManifestSHA256=' "$artifact_dir/build-info.txt"; then
    expected_koumori_info="$artifact_dir/build-info.txt"
    if $new_archive; then expected_koumori_info="$publish/build-info.txt"; fi
    expected_koumori_hash=$(awk -F= '$1 == "KoumoriManifestSHA256" {print $2}' "$expected_koumori_info")
    verify_koumori_model "$app/Models/Koumori" "$expected_koumori_hash"
    [[ -s "$app/Licenses/Koumori/ONNXRuntime-LICENSE.txt" && -s "$app/Licenses/Koumori/ONNXRuntime-ThirdPartyNotices.txt" ]] ||
        fail '归档缺少 ONNX Runtime 的许可声明。'
fi
if $shared_renderer; then
    for renderer_name in libSkiaSharp libHarfBuzzSharp; do
        renderer_framework="$app/Frameworks/$renderer_name.framework"
        verify_device_binary "$renderer_framework/$renderer_name"
        codesign --verify --strict "$renderer_framework"
    done
fi
codesign --verify --deep --strict "$app"
actual_team=$(codesign -d --verbose=4 "$app" 2>&1 | awk -F= '$1 == "TeamIdentifier" { print $2 }')
[[ $actual_team == "$team" ]] || fail "应用签名团队异常：${actual_team:-未知}"
[[ -f "$app/embedded.mobileprovision" ]] || fail '归档缺少嵌入的签名描述文件。'

app_symbols="$archive/dSYMs/$project_name.app.dSYM"
engine_symbols="$archive/dSYMs/$engine_name.framework.dSYM"
[[ -d $app_symbols ]] || fail '归档缺少应用调试符号。'
verify_uuid_match "$app/$project_name" "$app_symbols"
if [[ ! -d $engine_symbols ]]; then
    $new_archive || fail '现有归档缺少桥接库调试符号。'
    engine_source="$engine_build/$engine_name.xcframework/ios-arm64/dSYMs/$engine_name.framework.dSYM"
    [[ -d $engine_source ]] || fail '缺少桥接库设备切片的调试符号。'
    ditto "$engine_source" "$engine_symbols"
fi
verify_uuid_match "$framework/$engine_name" "$engine_symbols"

if $new_archive; then
    mobile_commit=$(git -C "$project_root" rev-parse --verify HEAD)
    mobile_status=clean
    if [[ -n $(git -C "$project_root" status --porcelain --untracked-files=normal -- \
        App Config Distribution NativeCore AegiNextMobile.xcodeproj global.json release.sh .gitmodules Vendor/AegiNext) ]]; then
        mobile_status=modified
    fi
    printf 'MobileCommit=%s\nMobileSourceStatus=%s\nBundleID=%s\nVersion=%s\nBuild=%s\n' \
        "$mobile_commit" "$mobile_status" "$bundle_id" "$version" "$build_number" >> "$publish/build-info.txt"
    mv -- "$publish" "$artifact_dir"
    archive="$artifact_dir/$project_name.xcarchive"
fi
printf '归档已完成：%s\n' "$archive"

if [[ -n $ipa_method ]]; then
    export_options="$staging/ExportOptions.plist"
    plutil -create xml1 "$export_options"
    plutil -insert method -string "$ipa_method" "$export_options"
    plutil -insert destination -string export "$export_options"
    plutil -insert teamID -string "$team" "$export_options"
    plutil -insert signingStyle -string automatic "$export_options"
    plutil -insert manageAppVersionAndBuildNumber -bool false "$export_options"
    export_arguments=(-exportArchive -archivePath "$archive" -exportPath "$staging/export"
        -exportOptionsPlist "$export_options")
    if (( ${#signing_arguments[@]} != 0 )); then export_arguments+=("${signing_arguments[@]}"); fi
    xcodebuild "${export_arguments[@]}" || fail "IPA 导出失败，归档保留于 $archive"
    shopt -s nullglob
    packages=("$staging/export/"*.ipa)
    (( ${#packages[@]} == 1 )) || fail 'Xcode 未导出唯一的 IPA。'
    unzip -tq "${packages[0]}" >/dev/null
    mv -- "${packages[0]}" "$artifact_dir/$project_name.ipa"
    printf 'IPA 已导出：%s\n' "$artifact_dir/$project_name.ipa"
fi
