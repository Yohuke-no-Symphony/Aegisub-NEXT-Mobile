import Foundation

struct ProjectAssetBrowser {
    struct Entry: Identifiable {
        let item: ProjectAssetItem?
        let image: ProjectAssetImage

        var id: String { item.map { "item." + $0.id } ?? "reference." + image.id }
        var name: String {
            if let item { return item.name }
            let path = (image.externalPath ?? image.relativePath).replacingOccurrences(of: "\\", with: "/")
            return URL(filePath: path).lastPathComponent
        }
    }

    struct FolderRow: Identifiable {
        let folder: ProjectAssetFolder
        let depth: Int
        let hasChildren: Bool
        var id: String { folder.id }
    }

    private let children: [String?: [ProjectAssetFolder]]
    let entries: [Entry]
    let references: [Entry]

    init(library: ProjectAssetLibrary, folderID: String?, search: String) {
        children = Dictionary(grouping: library.folders, by: \.parent).mapValues {
            $0.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        }
        let query = search.trimmingCharacters(in: .whitespacesAndNewlines)
        let images = Dictionary(uniqueKeysWithValues: library.images.map { ($0.id, $0) })
        entries = library.items.compactMap { item -> Entry? in
            guard query.isEmpty ? item.parent == folderID : item.name.localizedStandardContains(query),
                  let image = images[item.asset] else { return nil }
            return Entry(item: item, image: image)
        }.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }

        let listed = Set(library.items.map(\.asset))
        references = library.images.filter { $0.linked && !listed.contains($0.id) }
            .map { Entry(item: nil, image: $0) }
            .filter { query.isEmpty ? folderID == nil : $0.name.localizedStandardContains(query) }
            .sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    func folderRows(collapsed: Set<String>) -> [FolderRow] {
        var result: [FolderRow] = []
        func appendChildren(of parent: String?, depth: Int) {
            for folder in children[parent] ?? [] {
                result.append(.init(folder: folder, depth: depth, hasChildren: children[folder.id] != nil))
                if !collapsed.contains(folder.id) {
                    appendChildren(of: folder.id, depth: depth + 1)
                }
            }
        }
        appendChildren(of: nil, depth: 0)
        return result
    }
}
