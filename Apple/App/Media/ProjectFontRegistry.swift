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
    private static var registeredByLibrary: [URL: Set<URL>] = [:]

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
        registerLibrary(library)
    }

    static func registerLibrary(_ library: URL) {
        let libraryFonts = library.deletingLastPathComponent().appending(path: "fonts", directoryHint: .isDirectory)
        let enumerator = FileManager.default.enumerator(
            at: libraryFonts, includingPropertiesForKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey],
            options: [.skipsHiddenFiles, .skipsPackageDescendants]
        )
        var files = Set<URL>()
        while let file = enumerator?.nextObject() as? URL {
            if extensions.contains(file.pathExtension.lowercased()) { files.insert(file) }
        }
        for obsolete in registeredByLibrary[libraryFonts, default: []].subtracting(files) {
            _ = CTFontManagerUnregisterFontsForURL(obsolete as CFURL, .process, nil)
            registered.remove(obsolete)
        }
        for file in files { register(file) }
        registeredByLibrary[libraryFonts] = files.intersection(registered)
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
