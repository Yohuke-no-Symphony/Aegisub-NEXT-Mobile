import Foundation
import Observation

struct RecentProject: Codable, Identifiable {
    let path: String
    let bookmark: Data?

    var id: String { path }
    var file: URL { URL(fileURLWithPath: path) }
    var name: String { file.deletingPathExtension().lastPathComponent }
    var accessURL: URL { WorkbenchProjectStorage.resolve(bookmark)?.url ?? file }
}

@MainActor
@Observable
final class RecentProjectHistory {
    static let shared = RecentProjectHistory(defaults: .standard)
    private static let key = "workbench.recent-projects.v1"
    private static let limit = 20
    private let defaults: UserDefaults
    private(set) var entries: [RecentProject]

    init(defaults: UserDefaults) {
        self.defaults = defaults
        if let data = defaults.data(forKey: Self.key) {
            entries = (try? PropertyListDecoder().decode([RecentProject].self, from: data)) ?? []
        } else {
            let prefix = "projectPath."
            let paths = defaults.dictionaryRepresentation().keys.filter { $0.hasPrefix(prefix) }
            var migrated: [RecentProject] = []
            for key in paths.sorted() {
                guard let path = defaults.string(forKey: key), !path.isEmpty,
                      !migrated.contains(where: { $0.path == path }) else { continue }
                let bookmark = defaults.data(forKey: "projectBookmark." + key.dropFirst(prefix.count))
                migrated.append(RecentProject(path: path, bookmark: bookmark))
            }
            entries = Array(migrated.prefix(Self.limit))
            persist()
        }
    }

    func record(_ url: URL, bookmark: Data?, replacing previousPath: String? = nil) {
        let path = url.standardizedFileURL.path
        entries.removeAll { $0.path == previousPath || WorkbenchProjectStorage.sameLocation($0.file, url) }
        entries.insert(RecentProject(path: path, bookmark: bookmark), at: 0)
        if entries.count > Self.limit { entries.removeLast(entries.count - Self.limit) }
        persist()
    }

    func remove(_ entry: RecentProject) {
        entries.removeAll { $0.id == entry.id }
        persist()
    }

    private func persist() {
        do {
            defaults.set(try PropertyListEncoder().encode(entries), forKey: Self.key)
        } catch {
            NSLog("AegiNext recent projects: %@", error.localizedDescription)
        }
    }
}
