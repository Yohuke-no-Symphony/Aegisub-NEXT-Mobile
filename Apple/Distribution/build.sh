#!/bin/bash
set -euo pipefail

source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"

configuration=Debug
destination=''
test_selection=''
test_filters=()
test_bundle=''
build_test_bundle=false
result_bundle=''
simulator_appearance=''
device=''
team=''
bundle_id=''
core_source=''
install=false
allow_updates=false
shared_renderer=true

usage() {
    cat <<'HELP'
使用方式
  ./Apple/Distribution/build.sh [--configuration Debug|Release] [--destination DESTINATION]
  ./Apple/Distribution/build.sh --test unit|ui|all [--destination DESTINATION]
  ./Apple/Distribution/build.sh --install --device UDID --team TEAM_ID --bundle-id ID

默认使用免签名的 iOS 模拟器构建。模拟器测试使用本次创建的临时设备。
--device UDID                     指定真机用于构建、测试或安装
--only-testing IDENTIFIER          仅运行指定 XCTest 类或方法，可重复指定
--build-test-bundle                只为 iOS 模拟器构建 XCTest 测试包
--use-test-bundle PATH             复用已构建的 .xctestrun，须与 --test 同用
--result-bundle PATH               写入指定的 .xcresult，父目录须已存在
--simulator-appearance light|dark   为本次测试的临时模拟器设置外观
--team TEAM_ID --bundle-id ID     真机签名参数
--core-source PATH                开发用桌面源码路径
--shared-renderer                 使用共享 Skia/HarfBuzz 渲染（默认）
--system-renderer                 使用系统渲染
--allow-provisioning-updates      显式允许 Xcode 更新签名配置
HELP
}

while (( $# )); do
    case $1 in
        --configuration) require_value "$@"; configuration=$2; shift 2 ;;
        --destination) require_value "$@"; destination=$2; shift 2 ;;
        --test) require_value "$@"; test_selection=$2; shift 2 ;;
        --only-testing) require_value "$@"; test_filters+=("$2"); shift 2 ;;
        --build-test-bundle) build_test_bundle=true; shift ;;
        --use-test-bundle) require_value "$@"; test_bundle=$2; shift 2 ;;
        --result-bundle) require_value "$@"; result_bundle=$2; shift 2 ;;
        --simulator-appearance) require_value "$@"; simulator_appearance=$2; shift 2 ;;
        --device) require_value "$@"; device=$2; shift 2 ;;
        --team) require_value "$@"; team=$2; shift 2 ;;
        --bundle-id) require_value "$@"; bundle_id=$2; shift 2 ;;
        --core-source) require_value "$@"; core_source=$2; shift 2 ;;
        --install) install=true; shift ;;
        --allow-provisioning-updates) allow_updates=true; shift ;;
        --shared-renderer) shared_renderer=true; shift ;;
        --system-renderer) shared_renderer=false; shift ;;
        -h|--help) usage; exit 0 ;;
        *) fail "未知参数 $1。用 --help 查看支持的选项。" ;;
    esac
done

validate_configuration "$configuration"
case $test_selection in
    ''|unit|ui|all) ;;
    *) fail '--test 必须为 unit、ui 或 all。' ;;
esac

if $build_test_bundle && { [[ -n $test_selection$test_bundle ]] || $install; }; then
    fail '--build-test-bundle 仅执行构建。'
fi
if [[ -n $test_bundle && ( -z $test_selection || $test_bundle != *.xctestrun || ! -f $test_bundle ) ]]; then
    fail '--use-test-bundle 需要 --test 和已有的 .xctestrun 文件。'
fi
case $simulator_appearance in
    ''|light|dark) ;;
    *) fail '--simulator-appearance 必须为 light 或 dark。' ;;
esac
if [[ -z $test_selection ]] && { [[ -n $result_bundle$simulator_appearance ]] || (( ${#test_filters[@]} > 0 )); }; then
    fail '测试筛选、结果路径和模拟器外观需要 --test。'
fi

if $install && [[ -z $device ]]; then
    fail '真机安装需要 --device 指定设备 UDID。'
fi
if [[ -n $device ]]; then
    [[ -z $destination ]] || fail '请在 --device 与 --destination 中选择一种。'
    destination="platform=iOS,id=$device"
fi

case $destination in
    ''|'generic/platform=iOS Simulator'|'platform=iOS Simulator'|'platform=iOS Simulator,'*) platform=simulator ;;
    'generic/platform=iOS'|'platform=iOS,'*) platform=device ;;
    *) fail '--destination 必须指定 iOS 或 iOS Simulator。' ;;
esac

signing_arguments=()
if $build_test_bundle && [[ $platform != simulator ]]; then
    fail '--build-test-bundle 需要 iOS 模拟器目标。'
fi
if [[ $platform == device ]]; then
    [[ -z $simulator_appearance ]] || fail '真机测试无法设置模拟器外观。'
    validate_signing "$team" "$bundle_id"
    signing_arguments+=("DEVELOPMENT_TEAM=$team" "AEGINEXT_BUNDLE_IDENTIFIER=$bundle_id" CODE_SIGN_STYLE=Automatic)
    if $allow_updates; then
        signing_arguments+=(-allowProvisioningUpdates)
    fi
    if [[ -n $test_selection && $destination != 'platform=iOS,id='* ]]; then
        fail '真机测试需要 --device UDID 或 platform=iOS,id=UDID。'
    fi
else
    signing_arguments+=(CODE_SIGNING_ALLOWED=NO)
    if [[ -n $team || -n $bundle_id ]] || $allow_updates; then
        fail '模拟器构建无需签名参数。'
    fi
fi

prepare_xcode
[[ -d $project_file ]] || fail "找不到 Xcode 工程：$project_file"
core_arguments=(--configuration "$configuration")
if [[ -n $core_source ]]; then
    core_arguments+=(--core-source "$core_source")
fi
output_configuration=$configuration
renderer_setting=NO
if $shared_renderer; then
    core_arguments+=(--shared-renderer)
    output_configuration="$configuration-SharedRenderer"
    renderer_setting=YES
else
    core_arguments+=(--system-renderer)
fi
if [[ -z $test_bundle ]]; then
    "$project_root/Distribution/build-core.sh" "${core_arguments[@]}"
fi

derived_data="$project_root/build/DerivedData/$output_configuration/$platform"
lock_dir="$project_root/build/XcodeLocks"
lock="$lock_dir/$configuration-$platform.lock"
mkdir -p -- "$derived_data" "$lock_dir"
mkdir -- "$lock" || fail "同一配置和平台的 Xcode 构建正在运行：$configuration / $platform"
owned_simulator=''

cleanup() {
    local status=$?
    if [[ -n $owned_simulator ]]; then
        xcrun simctl shutdown "$owned_simulator" >/dev/null 2>&1 || true
        if ! xcrun simctl delete "$owned_simulator"; then
            printf '无法移除本次测试创建的模拟器：%s\n' "$owned_simulator" >&2
            if (( status == 0 )); then status=1; fi
        fi
    fi
    rmdir -- "$lock"
    exit "$status"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

create_test_simulator() {
    local model='' runtime_version='' identifier='' field selection
    local destination_fields=()
    IFS=, read -r -a destination_fields <<< "$destination"
    for field in "${destination_fields[@]}"; do
        case $field in
            name=*) model=${field#name=} ;;
            OS=*) runtime_version=${field#OS=} ;;
            id=*) identifier=${field#id=} ;;
        esac
    done
    if [[ $runtime_version == latest ]]; then runtime_version=''; fi

    # Use an installed simulator as a template without booting or deleting it.
    selection=$(xcrun simctl list -j | jq -er \
        --arg model "$model" --arg os "$runtime_version" --arg id "$identifier" '
        . as $state
        | [.runtimes[] | select(.isAvailable and .platform == "iOS")
           | . + {sortVersion: (.version | split(".") | map(tonumber))}
           | select(.sortVersion[0] >= 26)
           | select($os == "" or .version == $os)] | sort_by(.sortVersion) | reverse
        | [ .[] as $runtime
            | ($state.devices[$runtime.identifier] // [])[] as $device
            | select($device.isAvailable)
            | select(if $id != "" then ($device.udid | ascii_downcase) == ($id | ascii_downcase)
                 elif $model != "" then $device.name == $model
                 else $device.deviceTypeIdentifier | contains("iPad") end)
            | [$device.deviceTypeIdentifier, $runtime.identifier] ]
        | first | select(. != null) | @tsv
    ') || fail '找不到匹配的 iOS 26 或更新模拟器，请在 Xcode 安装运行时并选择现有设备型号。'
    local device_type runtime
    IFS=$'\t' read -r device_type runtime <<< "$selection"
    owned_simulator=$(xcrun simctl create "AegiNext Tests $(uuidgen)" "$device_type" "$runtime")
    [[ -n $owned_simulator ]] || fail '无法创建临时测试模拟器。'
    xcrun simctl bootstatus "$owned_simulator" -b
    if [[ -n $simulator_appearance ]]; then
        xcrun simctl ui "$owned_simulator" appearance "$simulator_appearance"
    fi
    destination="platform=iOS Simulator,id=$owned_simulator"
}

if [[ -n $test_selection && $platform == simulator ]]; then
    create_test_simulator
fi
destination=${destination:-'generic/platform=iOS Simulator'}

arguments=(-project "$project_file" -scheme "$project_name" -configuration "$configuration"
    -destination "$destination" -derivedDataPath "$derived_data"
    "AEGINEXT_NATIVE_DIR=$project_root/build/NativeCore/$output_configuration"
    "AEGINEXT_SHARED_RENDERER=$renderer_setting")
if (( ${#signing_arguments[@]} != 0 )); then arguments+=("${signing_arguments[@]}"); fi
build_arguments=("${arguments[@]}")

if [[ -n $test_selection ]]; then
    test_action=test
    if [[ -n $test_bundle ]]; then
        test_action=test-without-building
        arguments=(-xctestrun "$test_bundle" -destination "$destination")
    fi
    result_dir=''
    if [[ -n $result_bundle ]]; then
        result=$result_bundle
        [[ $result == *.xcresult && ! -e $result && -d $(dirname -- "$result") ]] ||
            fail '结果路径必须是父目录已经存在的新 .xcresult。'
    else
        result_root="$project_root/build/TestResults"
        mkdir -p -- "$result_root"
        result_dir=$(mktemp -d "$result_root/run.XXXXXX")
        result="$result_dir/$project_name.xcresult"
    fi
    arguments+=(-resultBundlePath "$result" -parallel-testing-enabled NO)
    if (( ${#test_filters[@]} > 0 )); then
        for test_filter in "${test_filters[@]}"; do
            arguments+=("-only-testing:$test_filter")
        done
    else
        case $test_selection in
            unit) arguments+=("-only-testing:${project_name}Tests") ;;
            ui) arguments+=("-only-testing:${project_name}UITests") ;;
        esac
    fi
    if ! xcodebuild "${arguments[@]}" "$test_action"; then
        [[ ! -d $result ]] || printf '测试结果：%s\n' "$result" >&2
        if [[ ! -d $result && -n $result_dir ]]; then rmdir -- "$result_dir"; fi
        exit 1
    fi
    printf '测试结果：%s\n' "$result"
else
    action=build
    if $build_test_bundle; then action=build-for-testing; fi
    xcodebuild "${arguments[@]}" "$action"
fi

if $install; then
    app=$(xcodebuild "${build_arguments[@]}" -showBuildSettings -json |
        jq -er --arg target "$project_name" '
            first(.[] | select(.target == $target and .buildSettings.PLATFORM_NAME == "iphoneos"))
            | .buildSettings
            | select((.TARGET_BUILD_DIR | type) == "string" and .FULL_PRODUCT_NAME == ($target + ".app"))
            | .TARGET_BUILD_DIR + "/" + .FULL_PRODUCT_NAME
        ') || fail '无法从 Xcode 构建设置定位设备应用。'
    [[ -d $app ]] || fail "找不到要安装的应用：$app"
    codesign --verify --strict "$app"
    [[ $(plist_value "$app/Info.plist" CFBundleIdentifier) == "$bundle_id" ]] ||
        fail '设备构建的 Bundle ID 与请求不符。'
    xcrun devicectl device install app --device "$device" "$app"
fi
