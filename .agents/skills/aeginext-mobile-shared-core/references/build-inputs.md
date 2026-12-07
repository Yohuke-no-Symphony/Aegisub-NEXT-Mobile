# Source overrides and build inputs

Run commands from the mobile repository root.

## Pinned desktop source

`Shared/Distribution/core-source.sh` resolves the default commit from the stage-zero gitlink at `Shared/Vendor/AegiNext`. It archives the required desktop projects and build files at that commit, applies the mobile build and Koumori AOT patches, and applies the preview patch and companion source when the shared renderer is enabled. `Shared/Distribution/prepare-core.sh` caches the prepared source by commit and input hashes.

Change the mobile patches or companion renderer source in `Shared/Distribution/` when the adaptation belongs to mobile. When a fix belongs upstream, make it in the desktop repository and update the mobile gitlink after the intended desktop commit is available. Treat the prepared `build/` trees as generated inputs. Use the pinned mode for release verification and record the mobile and desktop source revisions when comparing results.

## Test a local desktop checkout

The source override copies the selected desktop projects and build files, including working-tree edits, into an isolated tree before applying mobile patches. The examples use a sibling checkout named `aegi-next`. Substitute the actual path when needed.

### iOS

```bash
desktop_core="$(cd ../aegi-next && pwd)"
./Apple/Distribution/build.sh --core-source "$desktop_core"
```

Use `./Apple/Distribution/build-core.sh --core-source "$desktop_core"` when you only need the XCFramework. Pass the same override to `build.sh` when testing, so it rebuilds against that source.

### Android

```bash
(
    set -e
    desktop_core="$(cd ../aegi-next && pwd)"
    mobile_core="$(mktemp -d)"
    trap 'rm -rf -- "$mobile_core"' EXIT

    bash -euo pipefail -c '
        source Shared/Distribution/core-source.sh
        resolve_mobile_core "$1"
        prepare_mobile_core_source "$2" "$source_repository"
    ' prepare-mobile-core "$desktop_core" "$mobile_core"

    dotnet build Android/AegiNext.Mobile.Android.csproj \
        "-p:AegiNextSourceRoot=$mobile_core"
)
```

Use `AegiNextSourceRoot` with the prepared source tree for custom managed builds. Android packaging still requires the standard model and encoder inputs. Run `./build-core.sh --platform android` when those are missing or need to be refreshed.

## Diagnose packaged dependencies

- For a missing iOS XCFramework, verify the configuration and renderer mode used by Xcode. On a renderer or AOT link failure, inspect `Apple/Distribution/build-core.sh`, `Apple/Distribution/renderer-assets.sh`, and `Apple/NativeCore/AegiNextEngine.csproj` for framework and runtime slice selection.
- For Android inputs, inspect `Android/build/inputs/build-info.txt`, `Shared/Distribution/prepare-android-inputs.sh`, and `Android/Distribution/build-avc.py`. The ordinary Android build reuses a staged model when its build-info file exists. Rerun the Android preparation entry point after changing model or packaging inputs.
- For Koumori, `Shared/Distribution/koumori-model.sh` resolves the pinned assets from the desktop submodule, the neighboring training checkout, or `AEGINEXT_KOUMORI_MODEL_DIR`. It verifies the model against the pinned checksums and stages the licenses and notices. Use the script's version and hashes to diagnose a missing or stale input.
