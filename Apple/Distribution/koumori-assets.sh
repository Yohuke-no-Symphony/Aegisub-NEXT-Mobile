#!/bin/bash

source "$(dirname -- "${BASH_SOURCE[0]}")/../../Shared/Distribution/koumori-model.sh"

apple_koumori_backends=(coreml coreml-native)

apple_koumori_variant_key() {
    case $1 in
        coreml) printf 'KoumoriVariantManifestSHA256' ;;
        coreml-native) printf 'KoumoriNativeVariantManifestSHA256' ;;
        *) fail "Unknown Apple Koumori variant: $1." ;;
    esac
}

verify_apple_koumori_variants() {
    local model=$1 build_info=$2 allow_candidate=$3
    local variants="$model/Variants" entry backend expected key source
    if [[ -e $variants || -L $variants ]]; then
        [[ -d $variants && ! -L $variants ]] || fail 'Koumori Variants must be a regular directory.'
        for entry in "$variants/"* "$variants/".[!.]* "$variants/"..?*; do
            [[ -e $entry || -L $entry ]] || continue
            case ${entry##*/} in
                coreml|coreml-native) ;;
                *) fail "Unknown Apple Koumori variant: ${entry##*/}." ;;
            esac
        done
    fi
    for backend in "${apple_koumori_backends[@]}"; do
        key=$(apple_koumori_variant_key "$backend")
        expected=$(awk -F= -v key="$key" '$1 == key { print $2 }' "$build_info")
        source="$variants/$backend"
        if [[ -e $source || -L $source ]]; then
            [[ -n $expected ]] || fail "Unrecorded Apple Koumori variant: $backend."
            verify_koumori_variant "$backend" "$model" "$source" "$allow_candidate"
            [[ $(shasum -a 256 "$source/variant.json" | awk '{print $1}') == "$expected" ]] ||
                fail "Apple Koumori variant manifest checksum mismatch: $backend."
        elif [[ -n $expected ]]; then
            fail "Missing recorded Apple Koumori variant: $backend."
        fi
    done
}

prepare_koumori_assets() {
    prepare_koumori_model "${apple_koumori_backends[@]}"
    unzip -q "$ort_package/runtimes/ios/native/onnxruntime.xcframework.zip" \
        'onnxruntime.xcframework/ios-arm64/onnxruntime.framework/onnxruntime' \
        'onnxruntime.xcframework/ios-arm64_x86_64-simulator/onnxruntime.framework/onnxruntime' -d "$staging/ort"
}
