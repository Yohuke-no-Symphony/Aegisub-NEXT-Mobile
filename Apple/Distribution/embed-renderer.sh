#!/bin/bash
set -euo pipefail

source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
source "$(dirname -- "${BASH_SOURCE[0]}")/koumori-assets.sh"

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
model="$AEGINEXT_NATIVE_DIR/Koumori"
destination_model="$resources/Models/Koumori"
[[ -f "$model/manifest.json" ]] || fail 'Missing Koumori model. Run Distribution/build-core.sh.'
verify_apple_koumori_variants "$model" "$build_info" 1
mkdir -p -- "$destination_model"
rm -rf -- "$destination_model/Variants"
for item in "$model/"*; do
    [[ ${item##*/} != Variants ]] || continue
    /usr/bin/ditto "$item" "$destination_model/${item##*/}"
done
for backend in "${apple_koumori_backends[@]}"; do
    variant="$model/Variants/$backend"
    [[ -f "$variant/variant.json" ]] || continue
    if [[ $(jq -er '.validationStatus' "$variant/variant.json") != passed && ${AEGINEXT_KOUMORI_TEST_VARIANTS:-0} != 1 ]]; then
        continue
    fi
    encoder=$(jq -er '.encoderFile' "$variant/variant.json")
    target="$destination_model/Variants/$backend"
    mkdir -p -- "$target"
    /usr/bin/ditto "$variant/variant.json" "$target/variant.json"
    /usr/bin/ditto "$variant/$encoder" "$target/$encoder"
    verify_koumori_variant "$backend" "$destination_model" "$target"
done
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
