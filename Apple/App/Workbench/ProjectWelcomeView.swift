import SwiftUI

struct ProjectWelcomeView: View {
    let history: RecentProjectHistory
    let hasRecovery: Bool
    let create: () -> Void
    let browse: () -> Void
    let open: (RecentProject) -> Void
    let recover: () -> Void
    let settings: () -> Void
    let library: () -> Void
    @State private var search = ""

    private var filteredEntries: [RecentProject] {
        let query = search.trimmingCharacters(in: .whitespacesAndNewlines)
        return query.isEmpty ? history.entries : history.entries.filter { $0.path.localizedCaseInsensitiveContains(query) }
    }

    var body: some View {
        NavigationStack {
            List {
                Section {
                    Button("新建工程", systemImage: "doc.badge.plus", action: create)
                        .accessibilityIdentifier("welcome.new")
                    Button("打开工程", systemImage: "folder", action: browse)
                        .accessibilityIdentifier("welcome.open")
                    Button("资源库", systemImage: "books.vertical", action: library)
                        .accessibilityIdentifier("welcome.library")
                    if hasRecovery {
                        Button("恢复未保存的工程", systemImage: "arrow.counterclockwise", action: recover)
                            .accessibilityIdentifier("welcome.recover")
                    }
                }

                Section("最近工程") {
                    if history.entries.isEmpty {
                        Text("还没有最近打开的工程").foregroundStyle(.secondary)
                    } else if filteredEntries.isEmpty {
                        Text("没有匹配的工程").foregroundStyle(.secondary)
                    }
                    ForEach(filteredEntries) { entry in
                        Button { open(entry) } label: {
                            HStack(spacing: 12) {
                                Image(systemName: "document")
                                    .foregroundStyle(WorkbenchTheme.accent)
                                VStack(alignment: .leading, spacing: 3) {
                                    Text(verbatim: entry.name).font(.headline)
                                    Text(verbatim: entry.file.deletingLastPathComponent().path(percentEncoded: false))
                                        .font(.caption).foregroundStyle(.secondary).truncationMode(.head)
                                }
                                .lineLimit(1)
                                Spacer(minLength: 0)
                            }
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("welcome.recent." + entry.file.lastPathComponent)
                        .swipeActions(edge: .trailing, allowsFullSwipe: false) {
                            Button("从列表移除", role: .destructive) { history.remove(entry) }
                                .accessibilityIdentifier("welcome.remove")
                        }
                    }
                }
            }
            .navigationTitle("欢迎使用 AegiNext")
            .searchable(text: $search, prompt: "搜索工程")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    Button("设置", systemImage: "gearshape", action: settings)
                }
            }
        }
    }
}
