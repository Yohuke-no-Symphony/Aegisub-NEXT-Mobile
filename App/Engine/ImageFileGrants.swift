import Foundation

@MainActor
final class ImageFileGrants {
    private var active: [String: ScopedFileAccess] = [:]
    private var activeProject: String?
    var urls: [URL] { Array(Set(active.values.map(\.url))) }

    func remember(images: [ProjectAssetImage], directory: URL?, project: String, files: [URL], folders: [URL], defaults: UserDefaults) {
        for image in images where image.linked {
            guard let expected = image.url(in: directory) else { continue }
            let file = files.first { WorkbenchProjectStorage.sameLocation($0, expected) }
            let folder = folders.first { contains($0, expected) }
            guard let grant = file ?? folder, let bookmark = WorkbenchProjectStorage.bookmark(grant) else { continue }
            defaults.set(bookmark, forKey: bookmarkKey(project, image.id, expected))
            active.removeValue(forKey: accessKey(image.id, expected))
        }
    }

    func restore(snapshot: ProjectSnapshot, directory: URL?, defaults: UserDefaults) {
        if activeProject != snapshot.id {
            active.removeAll()
            activeProject = snapshot.id
        }
        var needed = Set<String>()
        for image in snapshot.assetLibrary?.images ?? [] where image.linked {
            guard let expected = image.url(in: directory) else { continue }
            let key = accessKey(image.id, expected)
            needed.insert(key)
            guard active[key] == nil,
                  let original = WorkbenchProjectStorage.resolve(defaults.data(forKey: bookmarkKey(snapshot.id, image.id, expected))),
                  WorkbenchProjectStorage.sameLocation(original.url, expected) || contains(original.url, expected) else { continue }
            active[key] = active.values.first(where: { $0.url == original.url }) ?? ScopedFileAccess(original.url)
            if original.stale, let renewed = WorkbenchProjectStorage.bookmark(original.url) {
                defaults.set(renewed, forKey: bookmarkKey(snapshot.id, image.id, expected))
            }
        }
        active = active.filter { needed.contains($0.key) }
    }

    private func contains(_ folder: URL, _ file: URL) -> Bool {
        let prefix = folder.standardizedFileURL.pathComponents
        let components = file.standardizedFileURL.pathComponents
        return components.count > prefix.count && components.starts(with: prefix)
    }

    private func accessKey(_ asset: String, _ url: URL) -> String { asset + ":" + url.standardizedFileURL.path }
    private func bookmarkKey(_ project: String, _ asset: String, _ url: URL) -> String {
        "imageBookmark." + project + "." + accessKey(asset, url)
    }
}
