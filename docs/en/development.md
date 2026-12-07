# AegiNext Mobile Development and Maintenance

**English** · [简体中文](../zh-cn/development.md)

`Apple/` contains the SwiftUI, UIKit, AVFoundation, and iOS NativeAOT bridge projects. The native C# client in `Android/` uses Android's document permissions, native media codecs, and a foreground service for media processing. `Shared/` contains the managed engine used by both platforms, the pinned desktop core submodule, offline model build scripts, icons, the English glossary, default settings, test fixtures, and the workbench design prototype.

## Development Environment

Both platforms use .NET SDK 10.0.404. Apple builds use Xcode 27.2. Android builds require the .NET Android workload, JDK 17, Android SDK 36, Build Tools 36, and an Android NDK with ARM64 support. Run these commands from the repository root using the pinned SDK.

```bash
git submodule update --init Shared/Vendor/AegiNext
dotnet workload install android
./build-core.sh

./Apple/Distribution/build.sh
./Apple/Distribution/build.sh --test unit
./Apple/Distribution/build.sh --test ui --destination 'platform=iOS Simulator,name=iPhone 17 Pro,OS=26.0'

dotnet build Android/AegiNext.Mobile.Android.csproj
```

The root `./build-core.sh` prepares Debug dependencies for both platforms by default. Use `--platform android` or `--platform ios` to prepare just one, or `--configuration Release` to prepare a Release build. The Android step prepares shared build inputs, the OpenH264 encoder, and NuGet dependencies. The iOS step produces an XCFramework for devices and simulators. Once it finishes, open `Apple/AegiNextMobile.xcodeproj` in Xcode.

Apple test results are written to `Apple/build/TestResults/`. Release builds export the Git-pinned desktop core to an isolated directory. To develop against a local desktop checkout, run `./Apple/Distribution/build-core.sh --core-source PATH`.

To test local desktop changes on Android, prepare a copy with the mobile build patches and pass it as `AegiNextSourceRoot`.

```bash
desktop_core=$(cd ../aegi-next && pwd)
mobile_core=$(mktemp -d)
bash -euo pipefail -c '
    source Shared/Distribution/core-source.sh
    resolve_mobile_core "$1"
    prepare_mobile_core_source "$2" "$source_repository"
' prepare-mobile-core "$desktop_core" "$mobile_core"
dotnet build Android/AegiNext.Mobile.Android.csproj -p:AegiNextSourceRoot="$mobile_core"
```

Both platforms bundle the Koumori `2026.10.25.14` model and its license. The build scripts read eight files from `Models/koumori` in the submodule or from `aegi-next-koumori/artifacts/model` in the adjacent training repository. Set `AEGINEXT_KOUMORI_MODEL_DIR` to use another directory. The scripts verify the files' SHA-256 checksums against a pinned manifest.

## Cross-Platform Acceptance

Ship user-facing features, interactions, designs, and layout changes for both platforms in the same merge request. Maintainers review the tests, paired screenshots, and affected manual scenarios for both platforms at the current commit. Run `python3 Shared/Tests/run-parity.py --check` to validate the scenario manifest. See [Cross-platform acceptance](../../Shared/Tests/Parity/README.md) for device configurations and acceptance commands.

## Release and Signing

Run `./release-ios.sh` or `./release-android.sh` in a terminal to choose release options interactively. The scripts use options supplied on the command line and prompt for missing choices. Both support `--help` and `--non-interactive`. Use a three-part numeric app version and a positive integer build number. Each script suggests the next build number for its platform.

### iOS

Use `--action install` to export a development-signed build and install it on a selected device. Use `export` to produce a local IPA or `upload` to send it to App Store Connect through Xcode. Automatic signing uses the existing Xcode configuration. Add `--allow-provisioning-updates` to let Xcode update provisioning profiles online. For manual signing, supply the certificate name or SHA-1 along with the provisioning profile name or UUID. Uploads can use a signed-in Xcode account or `--asc-key-path`, `--asc-key-id`, and `--asc-issuer-id`. The script saves Xcode's response as `upload-result.json` in the archive directory.

```bash
./release-ios.sh --list-devices
./release-ios.sh --action install --version 0.1.0
./release-ios.sh --non-interactive --action export --version 0.1.0 --build 10 --team TEAM_ID --auto-sign --ipa release-testing
./release-ios.sh --non-interactive --action install --archive Apple/Artifacts/0.1.0/10/AegiNextMobile.xcarchive --auto-sign --device DEVICE_ID
./release-ios.sh --non-interactive --action export --version 0.1.0 --build 11 --team TEAM_ID --signing manual --certificate "$CERTIFICATE_SHA1" --profile PROFILE_UUID --ipa release-testing
./release-ios.sh --non-interactive --action upload --version 0.1.0 --build 12 --team TEAM_ID --auto-sign
```

`Apple/Artifacts/<version>/<build>/` contains the archive, debug symbols, and build records. The script saves the archive before exporting, uploading, or installing on a device. If distribution fails, retry with the same `--archive`. The legacy entry point `./release.sh --version ... --build ... --team ... --bundle-id ... [--ipa debugging]` is still supported. You can also pass the path to an older archive directly to `release-ios.sh`.

### Android

Use the repository-pinned .NET SDK and Android workload, JDK 17, and Android SDK 36. Set `DOTNET_ROOT`, `JAVA_HOME`, and `ANDROID_HOME` to specify tool locations. The Release APK supports ARM64 devices running Android 14 (API 34) or later and targets API 36.

```bash
./release-android.sh --non-interactive --version 0.1.0 --build 1 --create-keystore "$HOME/Library/Application Support/AegiNext/Signing/android-release.jks" --key-alias aeginext
./release-android.sh --non-interactive --version 0.1.0 --build 2 --keystore "$HOME/Library/Application Support/AegiNext/Signing/android-release.jks" --key-alias aeginext
```

The Android build uses the NDK to compile a fallback H.264 encoder from the pinned Cisco OpenH264 2.7.0 source. Automatic mode falls back to it if the system video encoder fails. Hardware mode requires a hardware encoder. The first build downloads and verifies the source, and later builds reuse the local cache. For offline builds, set `AEGINEXT_OPENH264_ARCHIVE` to the official source tarball for commit `1bca62311e447fd9c39fc93de2c4b96cd5ce971c`. Use `ANDROID_NDK_HOME` to specify the toolchain. [OpenH264 2.7.0 upstream source](https://github.com/cisco/openh264/tree/1bca62311e447fd9c39fc93de2c4b96cd5ce971c)

Creating a keystore generates a long-lived, self-signed certificate. The script saves a random password in the macOS login keychain under the service `org.aeginext.mobile.android.release`. It uses the absolute keystore path as the account name for the store password and also accepts the legacy `<absolute-path>#<alias>` account name. Use the same keystore and alias for subsequent releases so users can upgrade their existing installations. Back up the keystore and its credentials. To use an existing keystore or sign in CI, pass `--store-pass env:VARIABLE`, `file:PATH`, or `keychain:SERVICE`. If the key password differs from the store password, add `--key-pass`. Keep new keystores outside the repository.

After a successful release, find `AegiNextMobile.apk`, `SHA256SUMS`, and `build-info.txt` with the certificate fingerprint in `Android/Artifacts/<version>/<build>/`. The script verifies the signature, application ID, version, architecture, 16 KB alignment, and bundled offline model. Add `--install --device SERIAL` to install after verification. Use `--list-devices` to list available devices.

## Workbench and Local Verification

Open a `.aeginext` file from **Project**, then use Files to select or relink media. Drag an empty area of the timeline to scroll, pinch to zoom continuously, and use the waveform and spectrogram views to inspect audio. Select a clip to drag it or move its keyframes. Edit subtitle text and timing in the subtitle list. Rich text supports per-character styling and karaoke timing. The effects panel provides keyframe, mask, and shape editing. Tap anywhere on a card to select it in the style and effect libraries. Personal libraries, window layouts, and recovery snapshots are saved in the app sandbox.

Use **Export** at the top of the workbench to write ASS, SRT, LRC, or Enhanced LRC files from all or selected tracks. Enhanced LRC retains word-level timing. If conversion loses information or the linked media's playback zero point is unknown, the export panel shows diagnostics and waits for confirmation before opening the save picker. Video export can burn subtitles into SDR H.264/AAC MP4 files. Open **Project → Task Center** to track audio analysis and video exports, cancel jobs, and save completed videos. iOS can grant background time for a user-initiated export. The default build uses the Skia/HarfBuzz renderer shared with the desktop app for both preview and video export. Use `--system-renderer` to build the Core Text compatibility path for development.

**Project → Settings** includes shortcuts, appearance and language, colors, post-processing, audio analysis, preview, and export presets. You can import desktop `.aegisettings` files from versions 1–4. The app applies supported fields on mobile and preserves the desktop data so you can export the settings again and import them on desktop.

Open **Resource Library** from the welcome screen or workbench to manage personal styles and effect scripts. In **Import & Export**, select any combination of `.aegilibrary`, `.aegistyles`, `.ass`, `.aegieffect`, and `.aegifx` files, then review conflicts before confirming. Select the saved items you want to share to export a `.aegilibrary` file. You can include fonts when every selected style's complete font family is in the app library. The script editor supports syntax highlighting and completion. Change the sample text, duration, style, or parameters to preview the current draft.

### Continuing a Project

Open **Subtitles → Subtitle tools → Automatic Timing** to analyze the current audio track, audition and adjust suggestions, and apply the timings you want. Overlapping suggestions go on separate tracks and the subtitle text is left blank for editing. **Timeline → Koumori Smart Snapping** matches subtitle start and end times independently as you drag. Set the maximum snap distance in **Settings → Audio Analysis**. Analysis runs on the device and can be cancelled from the Task Center.

**Project → Merge Projects** can merge several projects at once if they share the same canvas dimensions and reference white level. You can undo the entire merge in one step. Use **Project Assets** to manage images, folders, and image clips on the timeline. Imported images are copied into the project by default, and you can also link external files. If access expires, select the original image again. On iPhone, open **Project Assets** from **More**.

The app opens to the welcome screen, where you can create a project, open one from Files, or select one of the 20 most recent projects. Swipe left on a project row and tap **Remove from List** to remove the recent entry while keeping the file. If the window has an unsaved draft, the welcome screen shows **Recover Unsaved Project**. While editing, use **Project → Back to Welcome** to switch projects. If file access expires, you can still view the saved local snapshot and reselect the original file from the **Project** menu. When opening a project manually, the workbench prompts you to select its folder if access has yet to be granted. This lets it read referenced videos, images, and fonts. The app can reuse access to the same folder. Tap **Not now** to keep editing and grant access later through **Project → Authorize project folder**. **Save As** asks for a folder and filename, copies managed assets when saving to a different folder, and updates relative references.

**Project → Import Subtitles** provides import previews and conversion diagnostics for ASS, SRT, and LRC. The same `.lrc` entry point reads both line-level and Enhanced LRC word-level timing. While editing, use the track-header menu to manage tracks and the clip menu to copy clips and paste them at the playhead. The animation inspector supports ordered transforms and standard keyframes. Disabling a track affects the current window's preview and its default track selection for video export.

A video export uses a snapshot of the project and export settings taken when the job is submitted. If iOS grants background time, the export can continue after you leave the app. If the system ends the job, restart it from the beginning in the Task Center. If prompted, authorize the same source media again.

For local workflow testing, open a copy of the project “被搭讪了” from Files. Automated tests use a short variable-frame-rate fixture bundled with the test target.
