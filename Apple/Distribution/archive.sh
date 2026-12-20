#!/bin/bash
set -euo pipefail

source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
source "$(dirname -- "${BASH_SOURCE[0]}")/koumori-assets.sh"

version=''
build_number=''
team=''
bundle_id=''
ipa_method=''
action=archive
signing=automatic
certificate=''
profile=''
export_certificate=''
export_profile=''
archive_override=''
device=''
asc_key_path=''
asc_key_id=''
asc_issuer_id=''
allow_updates=false
shared_renderer=true

usage() {
    cat <<'HELP'
使用方式
  ./Apple/Distribution/archive.sh --version X.Y.Z --build N --team TEAM_ID --bundle-id ID [选项]

--ipa debugging|release-testing       导出本地 IPA（开发安装或注册设备分发）
--action archive|install|upload|export 执行归档、安装、上传或导出
--archive PATH                        复用现有 .xcarchive
--device UDID                         安装用真机
--signing automatic|manual            签名方式
--certificate NAME --profile NAME     手动归档签名证书和描述文件名称或 UUID
--export-certificate / --export-profile 可覆盖导出阶段的手动签名
--allow-provisioning-updates          显式允许 Xcode 更新签名配置
--shared-renderer                     使用共享 Skia/HarfBuzz 渲染（默认）
--system-renderer                     使用系统渲染
产物                                  Apple/Artifacts/<版本>/<构建号>/
已有归档时，可使用相同参数并加 --ipa 完成本地导出。
HELP
}

while (( $# )); do
    case $1 in
        --version) require_value "$@"; version=$2; shift 2 ;;
        --build) require_value "$@"; build_number=$2; shift 2 ;;
        --team) require_value "$@"; team=$2; shift 2 ;;
        --bundle-id) require_value "$@"; bundle_id=$2; shift 2 ;;
        --asc-key-path) require_value "$@"; asc_key_path=$2; shift 2 ;;
        --asc-key-id) require_value "$@"; asc_key_id=$2; shift 2 ;;
        --asc-issuer-id) require_value "$@"; asc_issuer_id=$2; shift 2 ;;
        --action) require_value "$@"; action=$2; shift 2 ;;
        --signing) require_value "$@"; signing=$2; shift 2 ;;
        --certificate) require_value "$@"; certificate=$2; shift 2 ;;
        --profile) require_value "$@"; profile=$2; shift 2 ;;
        --export-certificate) require_value "$@"; export_certificate=$2; shift 2 ;;
        --export-profile) require_value "$@"; export_profile=$2; shift 2 ;;
        --archive) require_value "$@"; archive_override=$2; shift 2 ;;
        --device) require_value "$@"; device=$2; shift 2 ;;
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
if [[ $action == archive && -n $ipa_method ]]; then action=export; fi
case $signing in
    automatic)
        [[ -z $certificate && -z $profile && -z $export_certificate && -z $export_profile ]] ||
            fail '指定签名证书或描述文件时需要 --signing manual。' ;;
    manual)
        [[ -n $certificate && -n $profile ]] || fail '手动签名需要 --certificate 与 --profile。'
        export_certificate=${export_certificate:-$certificate}
        export_profile=${export_profile:-$profile} ;;
    *) fail '--signing 必须为 automatic 或 manual。' ;;
esac
case $action in
    archive) ;;
    export) ipa_method=${ipa_method:-debugging} ;;
    install)
        [[ -n $device ]] || fail '安装需要指定 --device。'
        ipa_method=${ipa_method:-debugging} ;;
    upload)
        [[ -z $ipa_method || $ipa_method == app-store-connect ]] || fail '上传需要 app-store-connect 分发。'
        ipa_method=app-store-connect ;;
    *) fail '不支持的 --action。' ;;
esac
case $ipa_method in
    ''|debugging|release-testing|app-store-connect) ;;
    *) fail '不支持的 IPA 分发方式。' ;;
esac
if [[ $action == install && $ipa_method == app-store-connect ]]; then fail '安装请使用 debugging 或 release-testing 分发。'; fi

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
if [[ -n $asc_key_path || -n $asc_key_id || -n $asc_issuer_id ]]; then
    [[ $action == upload && -f $asc_key_path && -n $asc_key_id && -n $asc_issuer_id ]] ||
        fail '上传使用 API 密钥时需要 --asc-key-path、--asc-key-id、--asc-issuer-id。'
    signing_arguments+=(-authenticationKeyPath "$asc_key_path" -authenticationKeyID "$asc_key_id" -authenticationKeyIssuerID "$asc_issuer_id")
fi
new_archive=true

if [[ -n $archive_override ]]; then
    [[ -d $archive_override && ! -L $archive_override ]] || fail "找不到指定归档：$archive_override"
    archive=$(cd -- "$archive_override" && pwd -P)
    new_archive=false
elif [[ -e "$artifact_dir/$project_name.xcarchive" || -L $artifact_dir ]]; then
    [[ $action != archive && -d $artifact_dir && ! -L $artifact_dir ]] || fail "归档已存在：$artifact_dir"
    archive="$artifact_dir/$project_name.xcarchive"
    [[ -d $archive && ! -L $archive ]] || fail "没有可复用的归档：$archive"
    new_archive=false
elif [[ $action != archive && -d "$repo_root/Artifacts/$version/$build_number/$project_name.xcarchive" ]]; then
    archive="$repo_root/Artifacts/$version/$build_number/$project_name.xcarchive"
    new_archive=false
elif [[ -e $artifact_dir ]]; then
    fail "输出目录已被占用：$artifact_dir"
else
    archive="$publish/$project_name.xcarchive"
    mkdir -- "$publish"
    "$project_root/Distribution/build-core.sh" "${core_arguments[@]}"
    cp -- "$engine_build/build-info.txt" "$publish/build-info.txt"
    arguments=(-project "$project_file" -scheme "$project_name" -configuration Release
        -destination 'generic/platform=iOS' -derivedDataPath "$staging/DerivedData"
        -archivePath "$archive" -resultBundlePath "$publish/Archive.xcresult"
        "MARKETING_VERSION=$version" "CURRENT_PROJECT_VERSION=$build_number"
        "DEVELOPMENT_TEAM=$team" "AEGINEXT_BUNDLE_IDENTIFIER=$bundle_id"
        "AEGINEXT_NATIVE_DIR=$engine_build" "AEGINEXT_SHARED_RENDERER=$renderer_setting")
    if [[ $signing == manual ]]; then
        arguments+=(CODE_SIGN_STYLE=Manual "CODE_SIGN_IDENTITY=$certificate" "PROVISIONING_PROFILE_SPECIFIER=$profile")
    else
        arguments+=(CODE_SIGN_STYLE=Automatic)
    fi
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
archive_info="$(dirname -- "$archive")/build-info.txt"
if $new_archive || { [[ -f $archive_info ]] && grep -q '^KoumoriManifestSHA256=' "$archive_info"; }; then
    expected_koumori_info="$archive_info"
    if $new_archive; then expected_koumori_info="$publish/build-info.txt"; fi
    expected_koumori_hash=$(awk -F= '$1 == "KoumoriManifestSHA256" {print $2}' "$expected_koumori_info")
    verify_koumori_model "$app/Models/Koumori" "$expected_koumori_hash"
    expected_variant_hash=$(awk -F= '$1 == "KoumoriVariantManifestSHA256" {print $2}' "$expected_koumori_info")
    if [[ -n $expected_variant_hash ]]; then
        variant="$app/Models/Koumori/Variants/coreml"
        verify_koumori_variant coreml "$app/Models/Koumori" "$variant"
        [[ $(shasum -a 256 "$variant/variant.json" | awk '{print $1}') == "$expected_variant_hash" ]] ||
            fail '归档的 Koumori 加速模型清单校验失败。'
    elif [[ -e "$app/Models/Koumori/Variants" ]]; then
        fail '归档包含未记录的 Koumori 加速模型。'
    fi
    [[ -s "$app/Licenses/Koumori/ONNXRuntime-LICENSE.txt" && -s "$app/Licenses/Koumori/ONNXRuntime-ThirdPartyNotices.txt" ]] ||
        fail '归档缺少 ONNX Runtime 的许可声明。'
fi
if ! $new_archive; then
    if [[ -d "$app/Frameworks/libSkiaSharp.framework" || -d "$app/Frameworks/libHarfBuzzSharp.framework" ]]; then
        shared_renderer=true
    else
        shared_renderer=false
    fi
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
    if [[ -n $(git -C "$repo_root" status --porcelain --untracked-files=normal -- Apple Shared global.json release-ios.sh .gitmodules) ]]; then
        mobile_status=modified
    fi
    printf 'MobileCommit=%s\nMobileSourceStatus=%s\nBundleID=%s\nVersion=%s\nBuild=%s\n' \
        "$mobile_commit" "$mobile_status" "$bundle_id" "$version" "$build_number" >> "$publish/build-info.txt"
    mv -- "$publish" "$artifact_dir"
    archive="$artifact_dir/$project_name.xcarchive"
fi
printf '归档已完成：%s\n' "$archive"

if [[ $action != archive ]]; then
    [[ ! -L $artifact_dir ]] || fail "输出路径不能为符号链接：$artifact_dir"
    mkdir -p -- "$artifact_dir"
    if [[ $action == export && ( -e "$artifact_dir/$project_name.ipa" || -L "$artifact_dir/$project_name.ipa" ) ]]; then
        fail "IPA 已存在：$artifact_dir/$project_name.ipa"
    fi
    export_options="$staging/ExportOptions.plist"
    destination=export
    if [[ $action == upload ]]; then destination=upload; fi
    python3 - "$export_options" "$ipa_method" "$destination" "$team" "$signing" "$bundle_id" "$export_certificate" "$export_profile" <<'PYPLIST'
import plistlib
import sys
path, method, destination, team, signing, bundle_id, certificate, profile = sys.argv[1:]
options = dict(method=method, destination=destination, teamID=team, signingStyle=signing,
               manageAppVersionAndBuildNumber=False)
if signing == "manual":
    options.update(signingCertificate=certificate, provisioningProfiles={bundle_id: profile})
with open(path, "wb") as handle:
    plistlib.dump(options, handle)
PYPLIST
    export_arguments=(-exportArchive -archivePath "$archive" -exportPath "$staging/export"
        -exportOptionsPlist "$export_options")
    if (( ${#signing_arguments[@]} != 0 )); then export_arguments+=("${signing_arguments[@]}"); fi
    distribution_status=0
    xcodebuild "${export_arguments[@]}" || distribution_status=$?
    if [[ $action == upload ]]; then
        python3 - "$staging/upload.json" "$archive" "$distribution_status" <<'PYRECEIPT'
import datetime
import json
import sys
path, archive, status = sys.argv[1:]
with open(path, "w") as stream:
    json.dump(dict(archive=archive, uploaded=status == "0", xcodeExitCode=int(status),
                   time=datetime.datetime.now(datetime.timezone.utc).isoformat()), stream, indent=2)
    stream.write("\n")
PYRECEIPT
        mv -- "$staging/upload.json" "$artifact_dir/upload-result.json"
    fi
    (( distribution_status == 0 )) || fail "分发失败，可用 --archive 重试：$archive"
    if [[ $action == upload ]]; then
        printf 'App Store Connect 已接收上传：%s (%s)\n' "$version" "$build_number"
    else
        shopt -s nullglob
        packages=("$staging/export/"*.ipa)
        (( ${#packages[@]} == 1 )) || fail 'Xcode 未导出唯一的 IPA。'
        unzip -tq "${packages[0]}" >/dev/null
        if [[ $action == install ]]; then
            ditto -x -k "${packages[0]}" "$staging/install"
            install_app="$staging/install/Payload/$project_name.app"
            codesign --verify --deep --strict "$install_app"
            xcrun devicectl device install app --device "$device" "$install_app" ||
                fail "真机安装失败，可用 --archive 重试：$archive"
        else
            mv -- "${packages[0]}" "$artifact_dir/$project_name.ipa"
            printf 'IPA 已导出：%s\n' "$artifact_dir/$project_name.ipa"
        fi
    fi
fi
