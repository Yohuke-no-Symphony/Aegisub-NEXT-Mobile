#!/bin/bash
set -euo pipefail

source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"

build_info="$AEGINEXT_NATIVE_DIR/build-info.txt"
if [[ ! -f $build_info || $(sed -n 's/^MobileBridgeSHA256=//p' "$build_info") != "$(mobile_bridge_sha256)" ]]; then
    renderer=--system-renderer
    if [[ ${AEGINEXT_SHARED_RENDERER:-NO} == YES ]]; then renderer=--shared-renderer; fi
    printf 'error: The bundled mobile engine is out of date. Run Apple/Distribution/build-core.sh --configuration %s %s.\n' \
        "$CONFIGURATION" "$renderer" >&2
    exit 1
fi

resources="$TARGET_BUILD_DIR/$UNLOCALIZED_RESOURCES_FOLDER_PATH"
mkdir -p -- "$resources/Models" "$resources/Licenses"
[[ -f "$AEGINEXT_NATIVE_DIR/Koumori/manifest.json" ]] || { printf 'Missing Koumori model. Run Distribution/build-core.sh.\n' >&2; exit 1; }
rm -rf -- "$resources/Models/Koumori/Variants"
/usr/bin/ditto "$AEGINEXT_NATIVE_DIR/Koumori" "$resources/Models/Koumori"
variant="$resources/Models/Koumori/Variants/coreml/variant.json"
if [[ -f $variant && $(jq -er '.validationStatus' "$variant") != passed && ${AEGINEXT_KOUMORI_TEST_VARIANTS:-0} != 1 ]]; then
    rm -rf -- "$resources/Models/Koumori/Variants"
fi
/usr/bin/ditto "$AEGINEXT_NATIVE_DIR/KoumoriNotices" "$resources/Licenses/Koumori"
[[ ${AEGINEXT_SHARED_RENDERER:-NO} == YES ]] || exit 0
case "$PLATFORM_NAME" in
    iphoneos) slice=ios-arm64 ;;
    iphonesimulator) slice=ios-arm64-simulator ;;
    *) printf 'Unsupported renderer platform: %s\n' "$PLATFORM_NAME" >&2; exit 1 ;;
esac

destination="$TARGET_BUILD_DIR/$FRAMEWORKS_FOLDER_PATH"
mkdir -p -- "$destination"
for name in libSkiaSharp libHarfBuzzSharp; do
    framework="$AEGINEXT_NATIVE_DIR/$name.xcframework/$slice/$name.framework"
    [[ -f "$framework/$name" ]] || { printf 'Missing renderer framework: %s\n' "$framework" >&2; exit 1; }
    embedded="$destination/$name.framework"
    /usr/bin/ditto "$framework" "$embedded"
    rm -rf -- "$embedded/Headers" "$embedded/Modules"
    if [[ $PLATFORM_NAME == iphonesimulator ]]; then
        /usr/bin/codesign --force --sign - --timestamp=none "$embedded"
    elif [[ ${CODE_SIGNING_ALLOWED:-NO} == YES && -n ${EXPANDED_CODE_SIGN_IDENTITY:-} ]]; then
        /usr/bin/codesign --force --sign "$EXPANDED_CODE_SIGN_IDENTITY" --timestamp=none "$embedded"
    fi
done
