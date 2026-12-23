#!/bin/bash
set -euo pipefail

export LC_ALL=C.UTF-8 LANGUAGE=en DOTNET_CLI_UI_LANGUAGE=en-US

repo_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
platform=all
configuration=Debug

usage() {
    cat <<'HELP'
Usage
  ./build-core.sh [--platform all|android|ios] [--configuration Debug|Release]

By default, this prepares Debug dependencies for both Android and iOS.
Android prepares shared build inputs, the OpenH264 encoder, native speech libraries, and NuGet dependencies.
iOS builds the Native AOT XCFramework with the shared renderer and prepares its runtime assets.
HELP
}

fail() {
    printf 'Error: %s\n' "$1" >&2
    exit 2
}

while (( $# )); do
    case $1 in
        --platform)
            case ${2:-} in
                all|android|ios) platform=$2 ;;
                *) fail '--platform must be all, android, or ios.' ;;
            esac
            shift 2
            ;;
        --configuration)
            case ${2:-} in
                Debug|Release) configuration=$2 ;;
                *) fail '--configuration must be Debug or Release.' ;;
            esac
            shift 2
            ;;
        -h|--help) usage; exit 0 ;;
        *) fail "Unknown argument '$1'. Run with --help to see the available options." ;;
    esac
done

cd -- "$repo_root"

if [[ $platform != ios ]]; then
    printf '\n[Android] Preparing build dependencies\n'
    ./Shared/Distribution/prepare-android-inputs.sh --output Android/build/inputs
    python3 -B Android/Distribution/build-avc.py
    python3 -B Shared/Distribution/Speech/build.py android-arm64
    python3 -B Android/Distribution/speech_ort.py Android/build/inputs
    dotnet restore Android/AegiNext.Mobile.Android.csproj --disable-build-servers "-p:Configuration=$configuration"
    printf '[Android] Build dependencies are ready\n'
fi

if [[ $platform != android ]]; then
    printf '\n[iOS] Building the native core and preparing runtime assets\n'
    ./Apple/Distribution/build-core.sh --configuration "$configuration"
fi
