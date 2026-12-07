#!/bin/bash

koumori_version=2026.10.25.14
koumori_manifest_sha=4f458195635707879f5151a03e837d22ef25a38c6acac14cbff7ce7799b6c7b0

verify_koumori_model() {
    local model_dir=$1 expected_manifest=$2 component file hash
    [[ -n $expected_manifest && -f "$model_dir/manifest.json" && ! -L "$model_dir/manifest.json" ]] ||
        fail 'A complete Koumori model manifest is required.'
    [[ $(shasum -a 256 "$model_dir/manifest.json" | awk '{print $1}') == "$expected_manifest" ]] ||
        fail 'The Koumori model manifest does not match the pinned SHA-256 checksum.'
    for component in model snapModel encoder frontend encoderFrontend decoder encoderLicense; do
        file=$(jq -er --arg key "${component}File" '.[$key]' "$model_dir/manifest.json")
        hash=$(jq -er --arg key "${component}Sha256" '.[$key]' "$model_dir/manifest.json")
        [[ -f "$model_dir/$file" && ! -L "$model_dir/$file" ]] || fail "Koumori model file $file is missing."
        [[ $(shasum -a 256 "$model_dir/$file" | awk '{print $1}') == "$hash" ]] || fail "SHA-256 checksum mismatch for Koumori file $file."
    done
}

prepare_koumori_model() {
    local source_model=${AEGINEXT_KOUMORI_MODEL_DIR:-"$source_repository/Models/koumori"}
    if [[ ! -f "$source_model/manifest.json" && -z ${AEGINEXT_KOUMORI_MODEL_DIR:-} ]]; then
        source_model="$mobile_root/../aegi-next-koumori/artifacts/model"
    fi
    [[ -f "$source_model/manifest.json" ]] || fail 'Place the complete Koumori model in Shared/Vendor/AegiNext/Models/koumori or set AEGINEXT_KOUMORI_MODEL_DIR to its directory.'
    mkdir -p -- "$staging/Koumori" "$staging/KoumoriNotices" "$staging/ort"
    cp -P -- "$source_model"/{manifest.json,frontend.json,decoder.json,model.onnx,snap-model.onnx,encoder.onnx,encoder-frontend.json,WHISPER-LICENSE.txt} "$staging/Koumori/"
    verify_koumori_model "$staging/Koumori" "$koumori_manifest_sha"

    local ort_project="$staging/ort/RuntimeAssets.csproj" cache
    ort_version=$(xmllint --xpath 'string(//PackageVersion[@Include="Microsoft.ML.OnnxRuntime"]/@Version)' "$source_root/Directory.Packages.props")
    [[ -n $ort_version ]] || fail 'Could not determine the ONNX Runtime version pinned by the shared core.'
    cat > "$ort_project" <<EOF_PROJECT
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><PackageDownload Include="Microsoft.ML.OnnxRuntime" Version="[$ort_version]" /></ItemGroup>
</Project>
EOF_PROJECT
    dotnet restore "$ort_project" -p:NuGetAudit=false --disable-build-servers
    ort_package=''
    while IFS= read -r cache; do
        if [[ -f "${cache%/}/microsoft.ml.onnxruntime/$ort_version/LICENSE" ]]; then
            ort_package="${cache%/}/microsoft.ml.onnxruntime/$ort_version"
            break
        fi
    done < <(jq -er '.packageFolders | keys_unsorted[]' "$staging/ort/obj/project.assets.json")
    [[ -n $ort_package ]] || fail "Could not find the native ONNX Runtime package for version $ort_version."
    cp -- "$ort_package/LICENSE" "$staging/KoumoriNotices/ONNXRuntime-LICENSE.txt"
    cp -- "$ort_package/ThirdPartyNotices.txt" "$staging/KoumoriNotices/ONNXRuntime-ThirdPartyNotices.txt"
}
