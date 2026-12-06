import Foundation

struct ProjectAssetLibrary: Decodable {
    let copy: Bool
    let folders: [ProjectAssetFolder]
    let items: [ProjectAssetItem]
    let images: [ProjectAssetImage]

    func path(for folder: ProjectAssetFolder) -> String {
        var components = [folder.name]
        var current = folder.parent
        while let id = current, let next = folders.first(where: { $0.id == id }) {
            components.append(next.name)
            current = next.parent
        }
        return components.reversed().joined(separator: " / ")
    }

    func canMove(folder id: String, into candidate: ProjectAssetFolder) -> Bool {
        var current: String? = candidate.id
        while let key = current {
            if key == id { return false }
            current = folders.first(where: { $0.id == key })?.parent
        }
        return true
    }
}

struct ProjectAssetFolder: Decodable, Identifiable {
    let id: String
    let name: String
    let parent: String?
}

struct ProjectAssetItem: Decodable, Identifiable {
    let id: String
    let name: String
    let asset: String
    let parent: String?
}

struct ProjectAssetImage: Decodable, Identifiable {
    let id: String
    let relativePath: String
    let externalPath: String?
    let linked: Bool
    let uses: Int

    func url(in directory: URL?) -> URL? {
        if let externalPath { return externalPath.hasPrefix("/") ? URL(filePath: externalPath) : nil }
        return directory?.appending(path: relativePath)
    }
}

struct AssetLibraryCommand: Encodable {
    let kind = "editAssetLibrary"
    var action: String
    var id: String?
    var folderId: String?
    var name: String?
    var copy: Bool?
    var trackId: String?
    var layerId: String?
    var time: MediaTimestamp?
    var projectDirectory: String?
}

struct ResourceEditRequest: Encodable {
    let kind: String
    var files: [String]
    var projectDirectory: String
    var targetPath: String?
    var folderId: String?
    var assetId: String?
    var copy: Bool?
}

struct PreparedResourceResult: Decodable {
    let selectedLayer: String?
}
