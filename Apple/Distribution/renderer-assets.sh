#!/bin/bash

skia_renderer_version=3.119.4
harfbuzz_renderer_version=8.3.1.5
renderer_framework_names=(libSkiaSharp libHarfBuzzSharp)

restore_renderer_assets() {
    local work_dir=$1 project="$1/FrameworkPackages.csproj" restored="$1/obj/project.assets.json"
    local package_folders package_dir package_name version framework runtime binary architectures expected_id
    local -a required_packages=(skiasharp.nativeassets.ios harfbuzzsharp.nativeassets.ios)
    local -a package_versions=("$skia_renderer_version" "$harfbuzz_renderer_version")

    mkdir -p -- "$work_dir"
    cat > "$project" <<EOF_PROJECT
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageDownload Include="SkiaSharp.NativeAssets.iOS" Version="[$skia_renderer_version]" />
    <PackageDownload Include="HarfBuzzSharp.NativeAssets.iOS" Version="[$harfbuzz_renderer_version]" />
  </ItemGroup>
</Project>
EOF_PROJECT
    dotnet restore "$project"
    package_folders=$(jq -er '.packageFolders | keys_unsorted[]' "$restored")

    local i
    for i in "${!required_packages[@]}"; do
        package_name=${required_packages[i]}
        version=${package_versions[i]}
        framework=${renderer_framework_names[i]}
        package_dir=''
        while IFS= read -r cache; do
            if [[ -d "${cache%/}/$package_name/$version" ]]; then
                package_dir="${cache%/}/$package_name/$version"
                break
            fi
        done <<< "$package_folders"
        [[ -n $package_dir ]] || fail "Could not find the restored native renderer package $package_name $version."

        for runtime in ios iossimulator; do
            local input="$package_dir/runtimes/$runtime/native/$framework.framework"
            local target="$work_dir/$runtime/native/$framework.framework"
            [[ -d $input ]] || fail "The native renderer package is missing $framework.framework for $runtime."
            mkdir -p -- "$(dirname -- "$target")"
            ditto "$input" "$target"
            binary="$target/$framework"
            architectures=$(xcrun lipo -archs "$binary")
            if [[ $architectures != arm64 ]]; then
                xcrun lipo "$binary" -thin arm64 -output "$binary.arm64"
                mv -f -- "$binary.arm64" "$binary"
                if codesign -d "$binary" >/dev/null 2>&1; then codesign --remove-signature "$binary"; fi
            fi
            expected_id="@rpath/$framework.framework/$framework"
            [[ $(xcrun otool -D "$binary" | sed -n '2p') == "$expected_id" ]] ||
                fail "Unexpected install name for $framework on $runtime. Expected $expected_id."
            local reported_platform platform=IOS
            if [[ $runtime == iossimulator ]]; then platform=IOSSIMULATOR; fi
            reported_platform=$(binary_apple_platform "$binary")
            [[ $reported_platform == "$platform" ]] ||
                fail "Expected platform $platform for $framework on $runtime, found '$reported_platform'."
        done

        xcodebuild -create-xcframework \
            -framework "$work_dir/ios/native/$framework.framework" \
            -framework "$work_dir/iossimulator/native/$framework.framework" \
            -output "$(dirname -- "$work_dir")/$framework.xcframework"
    done
}
