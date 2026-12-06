#!/bin/bash

project_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
repo_root=$(cd -- "$project_root/.." && pwd -P)
project_name=AegiNextMobile
engine_name=AegiNextEngine
project_file="$project_root/$project_name.xcodeproj"

fail() {
    printf '错误：%s\n' "$1" >&2
    exit 1
}

require_value() {
    [[ -n ${2:-} && $2 != -* ]] || fail "$1 需要参数。"
}

validate_configuration() {
    [[ $1 == Debug || $1 == Release ]] || fail '--configuration 必须为 Debug 或 Release。'
}

validate_signing() {
    [[ $1 =~ ^[A-Z0-9]{10}$ ]] || fail '--team 需要 10 位大写字母或数字。'
    [[ $2 =~ ^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$ ]] || fail '--bundle-id 需要有效的应用标识。'
}

prepare_xcode() {
    [[ $(uname -m) == arm64 ]] || fail '当前构建支持 Apple Silicon Mac。'
    xcodebuild -version >/dev/null ||
        fail '请安装完整版 Xcode，并通过 xcode-select 或 DEVELOPER_DIR 选用该版本。'
    xcrun --sdk iphoneos --show-sdk-path >/dev/null || fail 'Xcode 缺少 iOS SDK。'
    xcrun --sdk iphonesimulator --show-sdk-path >/dev/null || fail 'Xcode 缺少 iOS Simulator SDK。'
}

plist_value() {
    plutil -extract "$2" raw -o - "$1"
}

binary_uuids() {
    xcrun dwarfdump --uuid "$1" | awk '/^UUID:/ { print $2, $3 }' | LC_ALL=C sort -u
}

verify_uuid_match() {
    local binary=$1 symbols=$2 uuid symbol_uuid
    uuid=$(binary_uuids "$binary") || fail "无法读取 UUID：$binary"
    symbol_uuid=$(binary_uuids "$symbols") || fail "无法读取调试符号 UUID：$symbols"
    [[ -n $uuid && $uuid == "$symbol_uuid" ]] || fail "调试符号与二进制不匹配：$binary"
}

binary_apple_platform() {
    xcrun vtool -show-build "$1" | awk '
        $1 == "platform" { print $2 }
        $1 == "cmd" && $2 == "LC_VERSION_MIN_IPHONEOS" { print "IOS" }
    '
}

verify_device_binary() {
    local binary=$1 platform
    [[ -f $binary ]] || fail "找不到二进制：$binary"
    [[ $(xcrun lipo -archs "$binary") == arm64 ]] || fail "需要 arm64 设备产物：$binary"
    platform=$(binary_apple_platform "$binary")
    [[ $platform == IOS ]] || fail "需要 iOS 设备切片，实际为 ${platform:-未知}：$binary"
}
