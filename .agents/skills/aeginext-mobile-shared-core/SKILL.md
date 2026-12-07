---
name: aeginext-mobile-shared-core
description: Build, integrate, develop, or debug the AegiNext Mobile Shared engine and its pinned desktop core. Use for engine APIs, iOS NativeAOT or Android managed integration, core source overrides, shared renderer and Koumori build inputs, and desktop compatibility.
---

# AegiNext Mobile Shared core

Work from the mobile repository root. Use the SDK pinned by `global.json` and check toolchain requirements in `docs/en/development.md`. Use Xcode for Apple and the .NET Android workload, JDK, Android SDK and ARM64 NDK for Android.

## Locate the shared contract

| Concern | Owning code |
| --- | --- |
| Mobile editing and rendering API | `Shared/Engine/MobileEngineSession.cs`, `EngineSession.cs` and its feature partials, `EngineRequest.cs`, `EngineSnapshot.cs` and its feature partials |
| Desktop model, editor, project formats, rendering, and Koumori | `Shared/Vendor/AegiNext`, the pinned desktop submodule, and the corresponding projects in the desktop checkout |
| iOS bridge | `Apple/NativeCore/AegiNextEngine.csproj` references the shared managed project and publishes NativeAOT. The contract crosses `Apple/NativeCore/NativeExports.cs` and `Apple/NativeCore/include/AegiNextEngine.h` into `Apple/App/Engine/EngineSession.swift` and the Swift request and response models. |
| Android host | `Android/AegiNext.Mobile.Android.csproj` references `Shared/Engine/AegiNext.Mobile.Engine.csproj` directly. Follow `Android/Services/WorkbenchHost.cs`, its feature partials, and `Android/Services/EngineJson.cs`. |
| Build inputs and shared resources | `Shared/Distribution/` owns desktop source preparation, mobile patches, and Koumori assets. `Shared/Resources/` holds packaged defaults, strings, design tokens, and effect-script hints. |

## Build and consume the core

If the desktop submodule is uninitialized, run `git submodule update --init Shared/Vendor/AegiNext`. Use `./build-core.sh` for normal Debug preparation on both platforms. Narrow it with `--platform ios` or `--platform android`. Use `--configuration Release` when preparing Release inputs.

- **iOS** produces `Apple/build/NativeCore/<configuration>-SharedRenderer/AegiNextEngine.xcframework` and its runtime assets. Build the app with `./Apple/Distribution/build.sh` or open `Apple/AegiNextMobile.xcodeproj` after preparing the core. Use the shared Skia/HarfBuzz renderer for normal verification. `--system-renderer` selects the iOS Core Text compatibility build and writes to a separate output directory.
- **Android** prepares the shared source, offline model inputs, OpenH264 native encoder, and NuGet dependencies. Build the app with `dotnet build Android/AegiNext.Mobile.Android.csproj`. The Android client consumes the managed Shared project as a project reference.
- **Managed engine only** prepares the pinned source cache with `bash Shared/Distribution/prepare-core.sh Shared/build/CoreInputs` and compiles it with `dotnet build Shared/Engine/AegiNext.Mobile.Engine.csproj`. Follow with the consuming client build when the change touches platform integration.

Read [Source overrides and build inputs](references/build-inputs.md) for local desktop development, patch ownership, and model or native asset problems.

## Develop and verify a change

1. Place reusable project behavior in the owning desktop Core or Application layer when both desktop and mobile need it. Put mobile protocol adaptation in the matching `Shared/Engine/EngineSession.*.cs` partial. Keep platform permissions, pickers, media and UI lifecycle, and persistence coordination with the owning host.
2. Trace the existing request from each host to the Shared implementation and back. Reuse `MobileEngineSession` and its synchronization. Preserve the UTF-8 JSON envelope with `kind`, existing field names and optionality, rational media timestamps with `numerator` and `denominator`, and response and error semantics. Update both callers when the contract changes. Use the existing `EngineRequest` and `EngineSnapshot` helpers so new serialization works with iOS NativeAOT and reflection-free JSON.
3. Keep existing editing transactions intact. Preserve prepare, review, and commit flows, undo boundaries, compatibility with older project data, and the host's file replacement protocol where applicable. For native ABI changes, update the C export, header, and Swift wrapper together. Preserve session and buffer ownership. `ReadRenderedPixels` borrows bytes for the duration of its callback, and C buffers follow the bridge release contract.
4. Build the shared engine and affected platform clients. Run focused XCTest classes with `./Apple/Distribution/build.sh --test unit --only-testing AegiNextMobileTests/EngineRoundTripTests`, substituting the relevant class or method for the feature. For data changes, exercise the same command and result through Android and verify relevant fixtures in `Shared/Tests/Fixtures/` against mobile and desktop open, save, and reopen. For rendering or export, compare the same timestamp and track selection through preview and rendered output. For user-visible changes, follow `Shared/Tests/Parity/README.md` for paired acceptance.
