import Foundation

struct WorkbenchPosition: Codable, Equatable {
    let projectID: String
    let trackID: String?
    let cueID: String?
    let layerID: String?
    let time: Double
}

struct WorkbenchRecovery: Codable {
    let version: Int
    let bytes: Data
    let drafts: [String: String]
    var richDrafts: [String: RichSubtitleDraft]?
    let position: WorkbenchPosition?
}

struct ProjectSaveCommand: Encodable {
    let kind = "saveProject"
    let path: String
    let sourceDirectory: String?
    let overwrite: Bool
}

enum WorkbenchProjectStorage {
    static func bookmark(_ url: URL) -> Data? {
        let access = ScopedFileAccess(url)
        return withExtendedLifetime(access) { try? url.bookmarkData() }
    }

    static func resolve(_ data: Data?) -> (url: URL, stale: Bool)? {
        guard let data else { return nil }
        var stale = false
        guard let url = try? URL(resolvingBookmarkData: data, bookmarkDataIsStale: &stale) else { return nil }
        return (url, stale)
    }

    static func sameLocation(_ lhs: URL, _ rhs: URL) -> Bool {
        lhs.standardizedFileURL.resolvingSymlinksInPath().path == rhs.standardizedFileURL.resolvingSymlinksInPath().path
    }

    static func read(_ url: URL, directoryAccess: URL? = nil) throws -> Data {
        try coordinatedRead(url, directoryAccess: directoryAccess) { try Data(contentsOf: $0) }
    }

    static func checkMediaAccess(_ url: URL) throws {
        try coordinatedRead(url) { try FileHandle(forReadingFrom: $0).close() }
    }

    private static func coordinatedRead<T>(_ url: URL, directoryAccess: URL? = nil,
                                           _ read: (URL) throws -> T) throws -> T {
        let access = ScopedFileAccess(url)
        let parent = directoryAccess.map(ScopedFileAccess.init)
        return try withExtendedLifetime((access, parent)) {
            var coordinationError: NSError?
            var result: Result<T, Error>?
            NSFileCoordinator().coordinate(readingItemAt: url, options: [], error: &coordinationError) { coordinatedURL in
                result = Result { try read(coordinatedURL) }
            }
            if let coordinationError { throw coordinationError }
            guard let result else { throw CocoaError(.fileReadUnknown) }
            return try result.get()
        }
    }

    static func save(_ core: EngineSession, to destination: URL, sourceDirectory: URL?,
                     sourceAccess: URL?, targetAccess: URL, overwrite: Bool) throws -> ProjectSnapshot {
        let source = sourceAccess.map(ScopedFileAccess.init)
        let target = ScopedFileAccess(targetAccess)
        return try withExtendedLifetime((source, target)) {
            var coordinationError: NSError?
            var result: Result<ProjectSnapshot, Error>?
            NSFileCoordinator().coordinate(writingItemAt: destination, options: overwrite ? [.forReplacing] : [],
                                           error: &coordinationError) { url in
                result = Result {
                    if overwrite, sameLocation(targetAccess, destination) {
                        return try core.overwriteDocument(at: url, projectURL: destination)
                    }
                    return try core.apply(ProjectSaveCommand(path: url.path, sourceDirectory: sourceDirectory?.path, overwrite: overwrite))
                }
            }
            if let coordinationError { throw coordinationError }
            guard let result else { throw CocoaError(.fileWriteUnknown) }
            return try result.get()
        }
    }
}
