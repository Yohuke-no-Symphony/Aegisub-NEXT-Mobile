#!/bin/bash

koumori_version=2026.10.25.14
koumori_manifest_sha=4f458195635707879f5151a03e837d22ef25a38c6acac14cbff7ce7799b6c7b0

verify_koumori_model() {
    local model_dir=$1 expected_manifest=$2 component file hash
    [[ -n $expected_manifest && -f "$model_dir/manifest.json" && ! -L "$model_dir/manifest.json" ]] ||
        fail '缺少完整的 Koumori 模型清单。'
    [[ $(shasum -a 256 "$model_dir/manifest.json" | awk '{print $1}') == "$expected_manifest" ]] ||
        fail 'Koumori 模型清单与构建锁定的摘要不符。'
    for component in model snapModel encoder frontend encoderFrontend decoder encoderLicense; do
        file=$(jq -er --arg key "${component}File" '.[$key]' "$model_dir/manifest.json")
        hash=$(jq -er --arg key "${component}Sha256" '.[$key]' "$model_dir/manifest.json")
        [[ -f "$model_dir/$file" && ! -L "$model_dir/$file" ]] || fail "缺少模型文件 $file。"
        [[ $(shasum -a 256 "$model_dir/$file" | awk '{print $1}') == "$hash" ]] || fail "Koumori 文件摘要无效：$file"
    done
}

prepare_koumori_assets() {
    local source_model=${AEGINEXT_KOUMORI_MODEL_DIR:-"$source_repository/Models/koumori"}
    if [[ ! -f "$source_model/manifest.json" && -z ${AEGINEXT_KOUMORI_MODEL_DIR:-} ]]; then
        source_model="$project_root/../aegi-next-koumori/artifacts/model"
    fi
    [[ -f "$source_model/manifest.json" ]] || fail '请将完整模型放入 Vendor/AegiNext/Models/koumori，或通过 AEGINEXT_KOUMORI_MODEL_DIR 指定目录。'
    mkdir -p -- "$staging/Koumori" "$staging/KoumoriNotices" "$staging/ort"
    cp -P -- "$source_model"/{manifest.json,frontend.json,decoder.json,model.onnx,snap-model.onnx,encoder.onnx,encoder-frontend.json,WHISPER-LICENSE.txt} "$staging/Koumori/"
    verify_koumori_model "$staging/Koumori" "$koumori_manifest_sha"

    local ort_project="$staging/ort/RuntimeAssets.csproj" package_root cache
    ort_version=$(xmllint --xpath 'string(//PackageVersion[@Include="Microsoft.ML.OnnxRuntime"]/@Version)' "$source_root/Directory.Packages.props")
    [[ -n $ort_version ]] || fail '未找到共享核心的 ONNX Runtime 版本。'
    cat > "$ort_project" <<EOF_PROJECT
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><PackageDownload Include="Microsoft.ML.OnnxRuntime" Version="[$ort_version]" /></ItemGroup>
</Project>
EOF_PROJECT
    dotnet restore "$ort_project"
    package_root=''
    while IFS= read -r cache; do
        if [[ -f "${cache%/}/microsoft.ml.onnxruntime/$ort_version/runtimes/ios/native/onnxruntime.xcframework.zip" ]]; then
            package_root="${cache%/}/microsoft.ml.onnxruntime/$ort_version"
            break
        fi
    done < <(jq -er '.packageFolders | keys_unsorted[]' "$staging/ort/obj/project.assets.json")
    [[ -n $package_root ]] || fail 'ONNX Runtime 缺少 iOS 原生静态库。'
    unzip -q "$package_root/runtimes/ios/native/onnxruntime.xcframework.zip" \
        'onnxruntime.xcframework/ios-arm64/onnxruntime.framework/onnxruntime' \
        'onnxruntime.xcframework/ios-arm64_x86_64-simulator/onnxruntime.framework/onnxruntime' -d "$staging/ort"
    cp -- "$package_root/LICENSE" "$staging/KoumoriNotices/ONNXRuntime-LICENSE.txt"
    cp -- "$package_root/ThirdPartyNotices.txt" "$staging/KoumoriNotices/ONNXRuntime-ThirdPartyNotices.txt"
}
