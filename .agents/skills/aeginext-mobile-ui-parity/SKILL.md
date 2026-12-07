---
name: aeginext-mobile-ui-parity
description: Align or review iOS and Android UI in AegiNext Mobile. Use for changes to layout, visual style, design, navigation, gestures, accessibility, localization, or user-visible states and defaults, including fixes to a platform discrepancy.
---

# AegiNext Mobile UI parity

Work from the mobile repository root. Read the affected iOS and Android feature entry points together and check the current iOS behavior against `Shared/Tests/Parity/scenes.json`. Use current iOS as the reference for an existing behavior. For a new or revised design, apply the requested behavior on both platforms. Land user-visible changes for both platforms in the same merge request.

## Find the owning code

| Area | iOS | Android |
| --- | --- | --- |
| Workbench, adaptive layout, and insets | `Apple/App/Workbench/WorkbenchView.swift`, `DockSurface.swift`, `WindowControlsInsetsReader.swift` in the same directory | `Android/Workbench/WorkbenchScreen.cs`, `WorkbenchWindow.cs`, `WorkbenchInsets.cs`, `DockLayout.cs`, `WorkbenchToolbar.cs` |
| Theme, shared design values, and forms | `Apple/App/Workbench/WorkbenchTheme.swift`, `WorkbenchDesign.swift`, and the owning SwiftUI panel | `Android/Workbench/WorkbenchUi.cs`, `WorkbenchDesign.cs`, `WorkbenchForm.cs`, and the owning panel |
| Editing, settings, and tasks | `Apple/App/Editing/`, `Apple/App/Settings/`, `Apple/App/Tasks/` | `Android/Editing/`, `Android/Settings/`, `Android/Tasks/` |
| UI text | `Shared/Resources/en.lproj/Localizable.strings` and `Apple/App/Resources/zh-Hans.lproj/Localizable.strings` | Same shared English resource via `Android/Workbench/WorkbenchUi.cs`, with Android-specific entries in `Android/Workbench/WorkbenchStrings.cs` |

## Apply the same design and behavior

- Use `Shared/Resources/workbench-design.json` for shared workbench colors, dimensions, breakpoints, and phone panel order. Both `WorkbenchDesign` implementations load it at runtime. Check the native consumers when changing a token or the panel order. Use points on iOS and density-independent units on Android, converting at the native layout boundary.
- Match the visual hierarchy, grouping, action order, labels, button and icon meaning, typography, spacings, touch targets, and selected, disabled, or destructive treatments. Reuse the app's panel, sheet, form, and row components. Check long English labels as well as Simplified Chinese.
- Follow the complete flow from entry to result. Include defaults, dirty or draft state, validation, empty and loading states, cancellation, errors, back or dismiss behavior, and selection or scroll retention when applicable. Preserve discoverability when actions move to a compact overflow menu. Keep accessible labels, focus, and keyboard actions aligned with the visible behavior.
- Compare phone tabs and regular docking in the relevant window sizes and orientations. Check the actual safe area and content viewport across resize and keyboard changes. Use native file pickers, permission prompts, and keyboards. Match the app action immediately before them and the success, cancellation, and recovery states after them.
- Use `Shared/web-prototype/` for design exploration. Use the running native apps for layout and interaction acceptance.

## Verify the affected scenarios

1. Keep the corresponding scenario entries in `Shared/Tests/Parity/scenes.json` current. Update `Apple/Tests/UI/ParityUITests.swift` and `Android/Tests/workbench_ui.py` when a scenario or its anchors change. Use equivalent stable identifiers for comparable elements. For geometry, use the existing iOS `parityBounds` helper and the Android workbench or parity resource IDs where appropriate.
2. Run `python3 Shared/Tests/run-parity.py --check` to validate the manifest. Follow `Shared/Tests/Parity/README.md` to collect paired evidence in a fresh output directory. Choose affected combinations with `--profile`, `--orientation`, `--language`, and `--appearance`. Use `--matrix` for initial full acceptance across phone and tablet, portrait and landscape, English and Simplified Chinese, and light and dark.
3. Review `review.html` and `evidence.json`. Check paired screenshots for spacing, labels, typography, icons, themes, and in-app modals. Geometry compares matched logical viewports with a one-point or one-dp tolerance for key anchors. If viewport matching fails, mark the affected geometry as pending.
4. For applicable scenarios, verify gestures, keyboard and window transitions, and system file operations on phones and tablets. Use matching fixture copies for data flows. Check the project after save and reopen or import and export in both directions when the workflow changes. Record the exact source commit, device, configuration, and manual results. `--allow-dirty` is available for local iteration. Use evidence from a clean commit for merge review, and rerun affected scenarios when the commit changes.
