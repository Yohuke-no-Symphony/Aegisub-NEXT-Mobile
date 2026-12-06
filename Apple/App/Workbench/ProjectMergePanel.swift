import SwiftUI
import UniformTypeIdentifiers

struct ProjectMergeSelection: Identifiable {
    let id = UUID()
    let urls: [URL]
    let target: String?
}

struct ProjectMergePanel: View {
    let session: WorkbenchSession
    let selection: ProjectMergeSelection
    @Environment(\.dismiss) private var dismiss
    @State private var sourceFolders: [URL] = []
    @State private var pickingFolder = false
    @State private var operation: Task<Void, Never>?
    @State private var failure: String?

    var body: some View {
        NavigationStack {
            Form {
                Section("来源工程") {
                    ForEach(Array(selection.urls.enumerated()), id: \.offset) { _, url in
                        Label(url.lastPathComponent, systemImage: "doc")
                    }
                }
                Section {
                    Button("授权工程文件夹", systemImage: "folder.badge.plus") { pickingFolder = true }
                    ForEach(sourceFolders, id: \.self) { url in Label(url.lastPathComponent, systemImage: "folder") }
                } footer: {
                    Text("如果 Files 中的工程使用随附图片或字体，请授权其所在文件夹。")
                }
                if let failure { Text(failure).foregroundStyle(WorkbenchTheme.warning) }
            }
            .navigationTitle("合并工程")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("取消") { operation?.cancel(); dismiss() }.disabled(session.isSavingProject) }
                ToolbarItem(placement: .confirmationAction) {
                    if operation != nil { ProgressView() }
                    else { Button("合并") { merge() }.accessibilityIdentifier("merge.confirm") }
                }
            }
            .fileImporter(isPresented: $pickingFolder, allowedContentTypes: [.folder]) { result in
                do {
                    let folder = try result.get()
                    if let target = session.projectURL, WorkbenchProjectStorage.sameLocation(folder, target.deletingLastPathComponent()) {
                        Task { await session.authorizeProjectDirectory(folder) }
                    }
                    if !sourceFolders.contains(where: { WorkbenchProjectStorage.sameLocation($0, folder) }) { sourceFolders.append(folder) }
                } catch { failure = error.localizedDescription }
            }
        }
        .interactiveDismissDisabled(session.isSavingProject)
        .onDisappear { operation?.cancel() }
    }

    private func merge() {
        guard selection.target == session.snapshot?.id else { failure = String(localized: "目标工程已切换。"); return }
        failure = nil
        operation = Task {
            defer { operation = nil }
            do {
                try await session.mergeProjects(selection.urls, folderGrants: sourceFolders)
                dismiss()
            } catch is CancellationError {} catch { failure = error.localizedDescription }
        }
    }
}
