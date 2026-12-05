import CoreText
import Foundation

struct ProjectFontReference: Decodable {
    let relativePath: String?
    let externalPath: String?
}

@MainActor
enum ProjectFontRegistry {
    private static let extensions = Set(["otf", "ttf", "ttc", "otc", "font"])
    private static var registered: Set<URL> = []

    static func register(project: URL?, fonts: [ProjectFontReference], library: URL) {
        let hasScope = project?.startAccessingSecurityScopedResource() == true
        defer { if hasScope { project?.stopAccessingSecurityScopedResource() } }
        let directory = project?.deletingLastPathComponent().standardizedFileURL.resolvingSymlinksInPath()

        for font in fonts {
            if let directory, let path = font.relativePath {
                let candidate = directory.appending(path: path).standardizedFileURL.resolvingSymlinksInPath()
                if candidate.path.hasPrefix(directory.path + "/") {
                    register(candidate)
                }
            }
            if let path = font.externalPath, path.hasPrefix("/") {
                register(URL(fileURLWithPath: path))
            }
        }
        let libraryFonts = library.deletingLastPathComponent().appending(path: "fonts", directoryHint: .isDirectory)
        let enumerator = FileManager.default.enumerator(
            at: libraryFonts, includingPropertiesForKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey],
            options: [.skipsHiddenFiles, .skipsPackageDescendants]
        )
        while let file = enumerator?.nextObject() as? URL {
            register(file)
        }
    }

    private static func register(_ url: URL) {
        guard extensions.contains(url.pathExtension.lowercased()), !registered.contains(url),
              let values = try? url.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey]),
              values.isRegularFile == true, values.isSymbolicLink != true,
              let size = values.fileSize, (1...64 * 1024 * 1024).contains(size) else {
            return
        }
        if CTFontManagerRegisterFontsForURL(url as CFURL, .process, nil) {
            registered.insert(url)
        }
    }
}
