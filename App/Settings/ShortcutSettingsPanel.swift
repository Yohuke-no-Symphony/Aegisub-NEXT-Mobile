import SwiftUI

struct ShortcutSettingsPanel: View {
    let settings = MobileSettings.shared
    @State private var editing: MobileShortcut?
    @State private var gesture = ""
    @State private var errorMessage: String?
    @State private var showEditor = false

    var body: some View {
        List(MobileShortcut.allCases) { command in
            Button {
                editing = command
                gesture = settings.shortcut(command)
                errorMessage = nil
                showEditor = true
            } label: {
                LabeledContent {
                    let value = settings.shortcut(command)
                    if value.isEmpty { Text("已禁用") }
                    else { Text(value).font(.footnote.monospaced()) }
                } label: { Text(command.title).foregroundStyle(.primary) }
            }
        }
        .navigationTitle("快捷键")
        .sheet(isPresented: $showEditor) {
            NavigationStack {
                Form {
                    if let editing {
                        TextField("快捷键", text: $gesture)
                            .autocorrectionDisabled()
                            .textInputAutocapitalization(.never)
                        Text("示例：CmdOrCtrl+Shift+A、Space、F8。留空可禁用快捷键。")
                            .foregroundStyle(.secondary)
                        Button("使用默认值") { gesture = editing.defaultGesture }
                    }
                    if let errorMessage { Text(errorMessage).foregroundStyle(WorkbenchTheme.warning) }
                }
                .navigationTitle(Text(editing?.title ?? "快捷键"))
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) { Button("取消") { showEditor = false } }
                    ToolbarItem(placement: .confirmationAction) { Button("保存", action: update) }
                }
            }
            .presentationDetents([.medium, .large])
        }
    }

    private func update() {
        guard let editing else { return }
        do {
            try settings.setShortcut(gesture, for: editing)
            showEditor = false
        } catch {
            errorMessage = error.localizedDescription
        }
    }
}
