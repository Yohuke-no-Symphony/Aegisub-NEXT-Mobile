import Foundation
import UniformTypeIdentifiers

enum SettingsPackage {
    static let type = UTType(importedAs: "com.yosymph.aeginext.settings", conformingTo: .zip)
    static let baseline = Bundle.main.url(forResource: "DefaultDesktop", withExtension: "aegisettings")
    static let limit = 128 * 1024 * 1024

    struct Contents: Decodable, Sendable {
        let version: Int
        let preferences: SettingsJSON
        let exportPresets: SettingsJSON
        let colorTags: SettingsJSON?
    }

    private struct Request: Encodable {
        let kind: String
        let path: String
        var target: String?
        var preferences: SettingsJSON?
        var exportPresets: SettingsJSON?
        var portableWorkspace: Bool?
    }

    static func inspect(_ url: URL) throws -> Contents {
        try EngineSession().query(Request(kind: "inspectSettings", path: url.path), as: Contents.self)
    }

    @concurrent
    static func importFile(_ url: URL, to destination: URL,
                           beforeInstall: @MainActor @Sendable (Contents) throws -> Void = { _ in }) async throws -> Contents {
        let scope = url.startAccessingSecurityScopedResource()
        defer { if scope { url.stopAccessingSecurityScopedResource() } }
        try FileManager.default.createDirectory(at: destination.deletingLastPathComponent(), withIntermediateDirectories: true)
        let copy = destination.deletingLastPathComponent().appending(path: UUID().uuidString + ".aegisettings")
        defer { try? FileManager.default.removeItem(at: copy) }
        var coordinationError: NSError?
        var copyResult: Result<Void, Error>?
        NSFileCoordinator().coordinate(readingItemAt: url, options: [], error: &coordinationError) { source in
            copyResult = Result {
                let size = try source.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
                guard size <= Self.limit else { throw CocoaError(.fileReadTooLarge) }
                try FileManager.default.copyItem(at: source, to: copy)
            }
        }
        if let coordinationError { throw coordinationError }
        guard let copyResult else { throw CocoaError(.fileReadUnknown) }
        try copyResult.get()
        let contents = try inspect(copy)
        try Task.checkCancellation()
        try await beforeInstall(contents)
        if FileManager.default.fileExists(atPath: destination.path) {
            _ = try FileManager.default.replaceItemAt(destination, withItemAt: copy)
        } else {
            try FileManager.default.moveItem(at: copy, to: destination)
        }
        return contents
    }

    @concurrent
    static func exportFile(source: URL, preferences: SettingsJSON?, exports: SettingsJSON?) async throws -> Data {
        let target = URL.temporaryDirectory.appending(path: UUID().uuidString + ".aegisettings")
        defer { try? FileManager.default.removeItem(at: target) }
        _ = try EngineSession().query(Request(kind: "writeSettings", path: source.path, target: target.path,
                                              preferences: preferences, exportPresets: exports, portableWorkspace: true), as: [String: SettingsJSON].self)
        return try Data(contentsOf: target)
    }
}
