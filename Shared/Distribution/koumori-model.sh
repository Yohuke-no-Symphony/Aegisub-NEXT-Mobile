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

verify_koumori_variant() {
    local backend=$1 model_dir=$2 source=$3
    local manifest="$source/variant.json" file digest status
    [[ -f $manifest && ! -L $source && ! -L $manifest ]] || fail 'Koumori variant paths must be regular files/directories.'
    status=$(jq -er '.validationStatus' "$manifest")
    [[ $status == passed || ( $status == candidate && ${AEGINEXT_KOUMORI_TEST_VARIANTS:-0} == 1 ) ]] ||
        fail 'The Koumori variant has not passed validation. Test builds can set AEGINEXT_KOUMORI_TEST_VARIANTS=1.'
    [[ $(jq -er '.schemaVersion' "$manifest") == 1 && $(jq -er '.backend' "$manifest") == "$backend" ]] ||
        fail 'Koumori variant schema or backend mismatch.'
    [[ $(jq -er '.baseModelId' "$manifest") == $(jq -er '.modelId' "$model_dir/manifest.json") &&
       $(jq -er '.baseEncoderSha256' "$manifest") == $(jq -er '.encoderSha256' "$model_dir/manifest.json") ]] ||
        fail 'Koumori variant was derived from a different base encoder.'
    file=$(jq -er '.encoderFile' "$manifest")
    digest=$(jq -er '.encoderSha256' "$manifest")
    [[ $file =~ ^[A-Za-z0-9._-]+\.onnx$ && -f "$source/$file" && ! -L "$source/$file" ]] ||
        fail 'Koumori variant encoder is missing or has an invalid file name.'
    [[ $(shasum -a 256 "$source/$file" | awk '{print $1}') == "$digest" ]] ||
        fail 'Koumori variant encoder checksum mismatch.'
}

prepare_koumori_variant() {
    local backend=$1 model_dir=$2
    local variants=${AEGINEXT_KOUMORI_VARIANTS_DIR:-"$mobile_root/../aegi-next-koumori/artifacts/models/mobile-acceleration-$koumori_version"}
    local source="$variants/$backend" file
    [[ -f "$source/variant.json" ]] || return 0
    if [[ -z ${AEGINEXT_KOUMORI_VARIANTS_DIR:-} && ${AEGINEXT_KOUMORI_TEST_VARIANTS:-0} != 1 &&
          $(jq -er '.validationStatus' "$source/variant.json") != passed ]]; then
        return 0
    fi
    verify_koumori_variant "$backend" "$model_dir" "$source"
    file=$(jq -er '.encoderFile' "$source/variant.json")
    mkdir -p -- "$model_dir/Variants/$backend"
    cp -P -- "$source/variant.json" "$source/$file" "$model_dir/Variants/$backend/"
}

prepare_koumori_model() {
    local backend=${1:-}
    local source_model=${AEGINEXT_KOUMORI_MODEL_DIR:-"$source_repository/Models/koumori"}
    if [[ ! -f "$source_model/manifest.json" && -z ${AEGINEXT_KOUMORI_MODEL_DIR:-} ]]; then
        source_model="$mobile_root/../aegi-next-koumori/artifacts/model"
    fi
    [[ -f "$source_model/manifest.json" ]] || fail 'Place the complete Koumori model in Shared/Vendor/AegiNext/Models/koumori or set AEGINEXT_KOUMORI_MODEL_DIR to its directory.'
    mkdir -p -- "$staging/Koumori" "$staging/KoumoriNotices" "$staging/ort"
    cp -P -- "$source_model"/{manifest.json,frontend.json,decoder.json,model.onnx,snap-model.onnx,encoder.onnx,encoder-frontend.json,WHISPER-LICENSE.txt} "$staging/Koumori/"
    verify_koumori_model "$staging/Koumori" "$koumori_manifest_sha"
    if [[ -n $backend ]]; then
        prepare_koumori_variant "$backend" "$staging/Koumori"
    fi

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
