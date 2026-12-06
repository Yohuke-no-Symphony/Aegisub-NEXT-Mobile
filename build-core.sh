#!/bin/bash
set -euo pipefail

repo_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
platform=all
configuration=Debug

usage() {
    cat <<'HELP'
使用方式
  ./build-core.sh [--platform all|android|ios] [--configuration Debug|Release]

默认准备 Android 和 iOS 的 Debug 构建依赖。
Android 准备共享构建输入、OpenH264 编码器和 NuGet 依赖。
iOS 生成共享渲染版 Native AOT XCFramework 和运行时资源。
HELP
}

fail() {
    printf '错误：%s\n' "$1" >&2
    exit 2
}

while (( $# )); do
    case $1 in
        --platform)
            case ${2:-} in
                all|android|ios) platform=$2 ;;
                *) fail '--platform 必须为 all、android 或 ios。' ;;
            esac
            shift 2
            ;;
        --configuration)
            case ${2:-} in
                Debug|Release) configuration=$2 ;;
                *) fail '--configuration 必须为 Debug 或 Release。' ;;
            esac
            shift 2
            ;;
        -h|--help) usage; exit 0 ;;
        *) fail "未知参数 $1。用 --help 查看支持的选项。" ;;
    esac
done

cd -- "$repo_root"

if [[ $platform != ios ]]; then
    printf '\n[Android] 准备构建依赖\n'
    ./Shared/Distribution/prepare-android-inputs.sh --output Android/build/inputs
    python3 -B Android/Distribution/build-avc.py
    dotnet restore Android/AegiNext.Mobile.Android.csproj --disable-build-servers "-p:Configuration=$configuration"
    printf '[Android] 构建依赖已就绪\n'
fi

if [[ $platform != android ]]; then
    printf '\n[iOS] 构建原生核心和运行时资源\n'
    ./Apple/Distribution/build-core.sh --configuration "$configuration"
fi
