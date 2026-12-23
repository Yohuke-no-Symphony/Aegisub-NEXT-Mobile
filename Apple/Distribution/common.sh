#!/bin/bash

project_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
repo_root=$(cd -- "$project_root/.." && pwd -P)
project_name=AegiNextMobile
engine_name=AegiNextEngine
project_file="$project_root/$project_name.xcodeproj"

fail() {
    printf 'Error: %s\n' "$1" >&2
    exit 1
}

require_value() {
    [[ -n ${2:-} && $2 != -* ]] || fail "$1 requires a value."
}

validate_configuration() {
    [[ $1 == Debug || $1 == Release ]] || fail '--configuration must be Debug or Release.'
}

validate_signing() {
    [[ $1 =~ ^[A-Z0-9]{10}$ ]] || fail '--team requires a 10-character ID made up of uppercase letters and digits.'
    [[ $2 =~ ^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$ ]] || fail '--bundle-id requires a valid app bundle identifier.'
}

prepare_xcode() {
    [[ $(uname -m) == arm64 ]] || fail 'This build requires an Apple silicon Mac.'
    xcodebuild -version >/dev/null ||
        fail 'Install the full version of Xcode and select it with xcode-select or DEVELOPER_DIR.'
    xcrun --sdk iphoneos --show-sdk-path >/dev/null || fail 'The selected Xcode installation is missing the iOS SDK.'
    xcrun --sdk iphonesimulator --show-sdk-path >/dev/null || fail 'The selected Xcode installation is missing the iOS Simulator SDK.'
}

plist_value() {
    plutil -extract "$2" raw -o - "$1"
}

binary_uuids() {
    xcrun dwarfdump --uuid "$1" | awk '/^UUID:/ { print $2, $3 }' | LC_ALL=C sort -u
}

verify_uuid_match() {
    local binary=$1 symbols=$2 uuid symbol_uuid
    uuid=$(binary_uuids "$binary") || fail "Could not read UUIDs from $binary."
    symbol_uuid=$(binary_uuids "$symbols") || fail "Could not read debug symbol UUIDs from $symbols."
    [[ -n $uuid && $uuid == "$symbol_uuid" ]] || fail "Debug symbol UUIDs do not match the binary at $binary."
}

binary_apple_platform() {
    xcrun vtool -show-build "$1" | awk '
        $1 == "platform" { print $2 }
        $1 == "cmd" && $2 == "LC_VERSION_MIN_IPHONEOS" { print "IOS" }
    '
}

verify_device_binary() {
    local binary=$1 platform
    [[ -f $binary ]] || fail "Binary not found at $binary."
    [[ $(xcrun lipo -archs "$binary") == arm64 ]] || fail "Expected an arm64 device binary at $binary."
    platform=$(binary_apple_platform "$binary")
    [[ $platform == IOS ]] || fail "Expected an iOS device slice at $binary, found '${platform:-unknown}'."
}

mobile_bridge_sha256() (
    cd -- "$repo_root"
    export LC_ALL=C
    find Apple/NativeCore Shared/Engine Shared/Distribution/Speech Shared/Resources/effect-script-hints.json Shared/Distribution/AegiNext.WorkspaceState.patch \
        \( -name bin -o -name obj \) -prune -o \
        -type f \( -name '*.cs' -o -name '*.cpp' -o -name 'build.py' -o -name 'CMakeLists.txt' -o -name 'whisper.patch' -o -name '*.csproj' -o -name '*.h' -o -name 'effect-script-hints.json' -o -name 'AegiNext.WorkspaceState.patch' \) -print0 |
        /usr/bin/sort -z | /usr/bin/xargs -0 /usr/bin/shasum -a 256 | /usr/bin/shasum -a 256 | /usr/bin/awk '{print $1}'
)
