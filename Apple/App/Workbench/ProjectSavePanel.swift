import SwiftUI

struct ProjectSaveDestination: Identifiable {
    let id = UUID()
    let directory: URL
}

struct ProjectSavePanel: View {
    let session: WorkbenchSession
    let directory: URL

    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var failure: String?
    @State private var confirmReplacement = false
    @State private var saving = false

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("工程文件名", text: $name)
                        .textInputAutocapitalization(.never)
                        .accessibilityIdentifier("project.save.name")
                    LabeledContent("目标文件夹", value: directory.lastPathComponent)
                }
                if let source = session.projectDirectoryURL, !WorkbenchProjectStorage.sameLocation(source, directory) {
                    Section {
                        Text("跨目录另存后，旧目录的撤销记录会清除。")
                            .foregroundStyle(.secondary)
                    }
                }
                if let failure {
                    Text(failure).foregroundStyle(.red)
                }
            }
            .navigationTitle("另存为")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }.disabled(saving)
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("保存") { confirmOrSave() }
                        .disabled(saving || name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                        .accessibilityIdentifier("project.save.confirm")
                }
            }
        }
        .onAppear { if name.isEmpty { name = session.title } }
        .interactiveDismissDisabled(saving)
        .confirmationDialog("替换已有工程？", isPresented: $confirmReplacement, titleVisibility: .visible) {
            Button("替换", role: .destructive) { save(overwrite: true) }
            Button("取消", role: .cancel) {}
        }
    }

    private func confirmOrSave() {
        do {
            let target = try session.projectSaveURL(in: directory, named: name)
            let scope = ScopedFileAccess(directory)
            let exists = withExtendedLifetime(scope) { FileManager.default.fileExists(atPath: target.path) }
            if exists { confirmReplacement = true }
            else { save(overwrite: false) }
        } catch {
            failure = error.localizedDescription
        }
    }

    private func save(overwrite: Bool) {
        guard !saving else { return }
        saving = true
        failure = nil
        Task {
            defer { saving = false }
            do {
                try await session.saveCopy(in: directory, named: name, overwrite: overwrite)
                dismiss()
            } catch {
                failure = error.localizedDescription
            }
        }
    }
}
