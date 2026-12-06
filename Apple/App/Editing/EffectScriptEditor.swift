import SwiftUI

struct EffectScriptEditor: View {
    @Environment(\.dismiss) private var dismiss
    let session: WorkbenchSession
    @State var draft: EffectScriptDraft

    var body: some View {
        NavigationStack {
            VStack(alignment: .leading, spacing: 10) {
                TextField("特效名称", text: $draft.title).textFieldStyle(.roundedBorder)
                TextEditor(text: $draft.source)
                    .font(.system(.body, design: .monospaced))
                    .autocorrectionDisabled()
                    .textInputAutocapitalization(.never)
                    .scrollContentBackground(.hidden)
                    .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 8))
                    .accessibilityLabel("特效 DSL 源码")
            }
            .padding()
            .navigationTitle("特效脚本")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("存入特效库") {
                        let name = draft.title.trimmingCharacters(in: .whitespacesAndNewlines)
                        let previous = session.errorMessage
                        session.saveEffect(name, source: draft.source)
                        if session.errorMessage == previous { dismiss() }
                    }
                    .disabled(draft.title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || draft.source.isEmpty)
                }
            }
        }
    }
}
