#!/bin/bash

source "$(dirname -- "${BASH_SOURCE[0]}")/../../Shared/Distribution/koumori-model.sh"

prepare_koumori_assets() {
    prepare_koumori_model coreml
    unzip -q "$ort_package/runtimes/ios/native/onnxruntime.xcframework.zip" \
        'onnxruntime.xcframework/ios-arm64/onnxruntime.framework/onnxruntime' \
        'onnxruntime.xcframework/ios-arm64_x86_64-simulator/onnxruntime.framework/onnxruntime' -d "$staging/ort"
}
