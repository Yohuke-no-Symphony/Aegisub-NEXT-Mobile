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

The root `./build-core.sh` prepares Debug dependencies for both platforms by default. Use `--platform android` or `--platform ios` to prepare just one, or `--configuration Release` to prepare a Release build. The Android step prepares shared build inputs, the OpenH264 encoder, native speech libraries, and NuGet dependencies. The iOS step produces an XCFramework for devices and simulators. Once it finishes, open `Apple/AegiNextMobile.xcodeproj` in Xcode.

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

Install Python 3.12 or newer, CMake and Ninja. On the first build, `Shared/Distribution/Speech/build.py` verifies the SHA-256 hashes of the whisper.cpp 1.9.6 source and sherpa-onnx 2.0.4 native packages and caches them in `Shared/build/Speech`. Android packages a single ONNX Runtime library. Both iOS slices link the bridge statically. `Shared/Distribution/core-source.sh` includes `AegiNext.Inference` and `AegiNext.Speech` in pinned builds and local source overrides. Patches apply only to the build copy. Other machines need the pinned desktop Git object before they can build an unpublished revision.

The Android sherpa-onnx 2.0.4 prebuilt library requires ONNX Runtime 1.28.2 symbol versions. `Android/Distribution/speech_ort.py` checks both input digests and binds the two imported C API symbols in the packaged copy to the app’s ONNX Runtime 1.31.0. Recheck the C API, symbols and digests on upgrades. Run `python3 -B Android/Tests/test_speech_ort.py`. Set `AEGINEXT_SPEECH_FIXTURES` as described below and run `python3 -B Android/Tests/test_speech_models.py` to test libraries extracted from the signed Debug APK on a disposable ARM64 emulator.

## Cross-Platform Acceptance

Ship user-facing features, interactions, designs, and layout changes for both platforms in the same merge request. Maintainers review the tests, paired screenshots, and affected manual scenarios for both platforms at the current commit. Run `python3 Shared/Tests/run-parity.py --check` to validate the scenario manifest. See [Cross-platform acceptance](../../Shared/Tests/Parity/README.md) for device configurations and acceptance commands.

### Offline speech model tests on iOS

Set `AEGINEXT_SPEECH_FIXTURES` in the Xcode Test action or in `EnvironmentVariables` of a temporary `.xctestrun` file. Use an absolute directory path that the test process can read. Put read-only copies of the following files in that directory and run `AegiNextMobileTests/MobileSpeechModelTests`. Both tests skip when the variable is unset.

| Fixture | File names |
|---|---|
| whisper.cpp sample audio | `jfk.wav` from `Shared/build/Speech/whisper/samples/` |
| Whisper Large v3 Q5 | `ggml-large-v3-q5_0.bin` |
| pyannote 3.0 and CAM++ | `model.onnx`, `embedding.onnx` |
| VoxLock v2 floating-point weights | `voxlock_enroll.onnx`, `voxlock_chunk.onnx` |

The tests import and select local models in temporary storage. They use an isolated library to check transcription, text insertion into selected intervals, voice training, speaker recognition, target extraction, subtitle generation, undo, and reopening. They never download models. Enrollment and recognition use the same recording to check the workflow. Evaluate recognition on independent recordings and hardware acceleration on physical devices separately.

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

**Project → Settings** includes shortcuts, appearance and language, colors, post-processing, audio analysis, speech analysis and preview. Import desktop `.aegisettings` versions 1–6. Version 6 exports omit video presets, device choices and local model paths. Manage presets in **Resource Library → Export Presets**. The export panel uses the same library. Migration merges existing mobile and legacy settings presets while preserving library entries. Mobile height and quality overrides stay on the device.

Open **Resource Library** from the welcome screen or workbench to manage personal styles, effect scripts, character voices and export presets. In **Import & Export**, select any combination of `.aegilibrary`, `.aegistyles`, `.ass`, `.aegivoice`, `.aegiexports`, `.aegieffect`, and `.aegifx` files, then review conflicts before confirming. Select the saved items you want to share to export a `.aegilibrary` file. You can include fonts when every selected style's complete font family is in the app library. The script editor supports syntax highlighting and completion. Change the sample text, duration, style, or parameters to preview the current draft.

### Continuing a Project

Open **Speech Analysis** from **More** or the subtitle toolbar on a phone, or use the dockable panel on a tablet. Automatic timing, speaker analysis and standalone transcription share local 16 kHz mono audio. Review candidates and use **Transcribe Selected** to fill text without changing their timing. Applying the selection creates new tracks in one undoable edit. Overlaps go on separate tracks. Run analysis again after switching the project or audio track. Task Center shows device details and cancellation controls. Set the Koumori smart snap distance in **Settings → Speech Analysis**. It defaults to 250 ms and accepts 1–1000 ms.

In **Manage Models**, explicitly download a model or import local files. Choose a Whisper GGML file or model directory. Speaker models must match the catalog. Select both VoxLock weights together. Each engine remembers its device. Only automatic mode permits fallback. Manually selected backends report failures and retain the selection. Koumori supports Core ML or QNN where available. NNAPI cannot guarantee a GPU or NPU. Whisper on iOS supports Metal and compatible Core ML packages. Android Whisper and speaker analysis on both platforms currently use the CPU. Record hardware, requested device, actual backend and errors when validating acceleration on physical devices.

Use the voice library to register samples, train and apply voiceprint versions, and select a character for targeted extraction. Choose samples or models explicitly when sharing. Project v22 stores independent speaker snapshots. The shared core migrates older projects. Rich text edits use UTF-16 ranges. Formatting at the caret applies to new input after the input method commits its marked text.

Run `dotnet test Shared/Tests/Engine.Tests` for shared regression tests. Android test projects are in `Android/Tests/AudioAnalysis`, `Speech`, `WorkbenchMenu` and `VideoPresets`. See the [paired test guide](../../Shared/Tests/Parity/README.md) for capture commands and scenarios.

**Project → Merge Projects** can merge several projects at once if they share the same canvas dimensions and reference white level. You can undo the entire merge in one step. Use **Project Assets** to manage images, folders, and image clips on the timeline. Imported images are copied into the project by default, and you can also link external files. If access expires, select the original image again. On iPhone, open **Project Assets** from **More**.

The app opens to the welcome screen, where you can create a project, open one from Files, or select one of the 20 most recent projects. Swipe left on a project row and tap **Remove from List** to remove the recent entry while keeping the file. If the window has an unsaved draft, the welcome screen shows **Recover Unsaved Project**. While editing, use **Project → Back to Welcome** to switch projects. If file access expires, you can still view the saved local snapshot and reselect the original file from the **Project** menu. When opening a project manually, the workbench prompts you to select its folder if access has yet to be granted. This lets it read referenced videos, images, and fonts. The app can reuse access to the same folder. Tap **Not now** to keep editing and grant access later through **Project → Authorize project folder**. **Save As** asks for a folder and filename, copies managed assets when saving to a different folder, and updates relative references.

**Project → Import Subtitles** provides import previews and conversion diagnostics for ASS, SRT, and LRC. The same `.lrc` entry point reads both line-level and Enhanced LRC word-level timing. While editing, use the track-header menu to manage tracks and the clip menu to copy clips and paste them at the playhead. The animation inspector supports ordered transforms and standard keyframes. Disabling a track affects the current window's preview and its default track selection for video export.

A video export uses a snapshot of the project and export settings taken when the job is submitted. If iOS grants background time, the export can continue after you leave the app. If the system ends the job, restart it from the beginning in the Task Center. If prompted, authorize the same source media again.

For local workflow testing, open a copy of the project “被搭讪了” from Files. Automated tests use a short variable-frame-rate fixture bundled with the test target.
