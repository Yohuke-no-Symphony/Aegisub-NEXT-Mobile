import SwiftUI

struct ShortcutSettingsPanel: View {
    let settings = MobileSettings.shared
    @State private var editing: MobileShortcut?

    var body: some View {
        List(MobileShortcut.allCases) { command in
            Button { editing = command } label: {
                LabeledContent {
                    ShortcutKeycaps(gesture: settings.shortcut(command))
                } label: { Text(command.title).foregroundStyle(.primary) }
            }
            .accessibilityIdentifier("shortcut.command.\(command.rawValue)")
        }
        .navigationTitle("快捷键")
        .sheet(item: $editing) { command in
            ShortcutEditor(command: command, settings: settings)
                .presentationDetents([.medium, .large])
        }
    }
}

private struct ShortcutEditor: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(\.locale) private var locale
    @FocusState private var textFocused: Bool
    let command: MobileShortcut
    let settings: MobileSettings

    @State private var gesture: String
    @State private var recording = true
    @State private var manual = false
    @State private var errorMessage: String?

    init(command: MobileShortcut, settings: MobileSettings) {
        self.command = command
        self.settings = settings
        _gesture = State(initialValue: settings.shortcut(command))
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    if manual {
                        TextField("快捷键", text: $gesture)
                            .autocorrectionDisabled()
                            .textInputAutocapitalization(.never)
                            .focused($textFocused)
                            .accessibilityIdentifier("shortcut.text")
                            .onChange(of: gesture) { errorMessage = nil }
                    } else {
                        ShortcutKeycaps(gesture: gesture)
                            .accessibilityIdentifier("shortcut.preview")
                    }
                    Button {
                        manual = false
                        textFocused = false
                        errorMessage = nil
                        recording.toggle()
                    } label: {
                        Label(recording ? "按下要使用的组合键" : "录制快捷键", systemImage: "keyboard")
                    }
                    .accessibilityIdentifier("shortcut.record")
                    if !manual {
                        Button("手动输入") {
                            recording = false
                            manual = true
                            gesture = gesture.replacingOccurrences(of: "CmdOrCtrl", with: "cmd", options: .caseInsensitive)
                                .replacingOccurrences(of: "Meta+", with: "cmd+", options: .caseInsensitive)
                            errorMessage = nil
                            textFocused = true
                        }
                        .accessibilityIdentifier("shortcut.manual")
                    }
                    if let errorMessage { Text(errorMessage).foregroundStyle(WorkbenchTheme.warning) }
                }
                Section {
                    Button("清除快捷键") { use("") }
                        .accessibilityIdentifier("shortcut.clear")
                    Button("使用默认值") { use(command.defaultGesture) }
                }
            }
            .background {
                ShortcutRecorder(isRecording: recording, onCapture: use, onCancel: { recording = false },
                                 onUnsupported: { errorMessage = String(localized: "此按键无法用作快捷键。", locale: locale) })
                    .frame(width: 0, height: 0)
                    .accessibilityHidden(true)
            }
            .navigationTitle(Text(command.title))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("保存") {
                        do {
                            try settings.setShortcut(gesture, for: command)
                            dismiss()
                        } catch { errorMessage = error.localizedDescription }
                    }
                    .accessibilityIdentifier("shortcut.save")
                }
            }
        }
    }

    private func use(_ value: String) {
        recording = false
        manual = false
        textFocused = false
        errorMessage = nil
        gesture = value
    }
}
