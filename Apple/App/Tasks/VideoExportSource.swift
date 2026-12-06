import CryptoKit
import Foundation

struct VideoExportSource: Codable, Sendable {
    let url: URL
    let bookmark: Data?
    let directoryBookmark: Data?
    let relativePath: String?
    let fingerprint: Fingerprint

    struct Fingerprint: Codable, Equatable, Sendable {
        let bytes: Int64
        let sha256: String
    }

    struct Access {
        let url: URL
        private let scopes: [URL]

        init(url: URL, scopes: [URL]) {
            self.url = url
            self.scopes = scopes
        }

        func close() {
            for scope in scopes.reversed() { scope.stopAccessingSecurityScopedResource() }
        }
    }

    enum Failure: LocalizedError {
        case unavailable
        case changed

        var errorDescription: String? {
            switch self {
            case .unavailable: String(localized: "请重新选择压制时使用的原素材。")
            case .changed: String(localized: "所选文件与发起压制时的素材内容不同。")
            }
        }
    }

    static func capture(url: URL, projectAccess: URL?) throws -> Self {
        let scopes = [projectAccess, url].compactMap { $0 }.filter { $0.startAccessingSecurityScopedResource() }
        defer { for scope in scopes.reversed() { scope.stopAccessingSecurityScopedResource() } }

        let directory = projectAccess.flatMap { candidate in
            (try? candidate.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) == true ? candidate : nil
        }
        let relativePath = directory.flatMap { relativePath(of: url, in: $0) }
        return Self(url: url, bookmark: try? url.bookmarkData(),
                    directoryBookmark: relativePath == nil ? nil : directory.flatMap { try? $0.bookmarkData() },
                    relativePath: relativePath, fingerprint: try fingerprint(of: url))
    }

    func replacingURL(_ candidate: URL) throws -> Self {
        let replacement: Self
        do {
            replacement = try Self.capture(url: candidate, projectAccess: nil)
        } catch is CancellationError {
            throw CancellationError()
        } catch {
            throw Failure.unavailable
        }
        guard replacement.fingerprint == fingerprint else { throw Failure.changed }
        return replacement
    }

    func accessVerified() throws -> Access {
        let directory = Self.resolve(directoryBookmark)
        let parentScope = directory.flatMap { $0.startAccessingSecurityScopedResource() ? $0 : nil }
        var retained = false
        defer {
            if !retained { parentScope?.stopAccessingSecurityScopedResource() }
        }

        let relativeURL: URL? = if let directory, let relativePath {
            Self.childURL(relativePath, in: directory)
        } else { nil }
        let candidates = [Self.resolve(bookmark), relativeURL, url].compactMap { $0 }
        var seen = Set<URL>()
        var foundDifferentContent = false
        for candidate in candidates where seen.insert(candidate).inserted {
            try Task.checkCancellation()
            let hasScope = candidate.startAccessingSecurityScopedResource()
            do {
                let current = try Self.fingerprint(of: candidate)
                if current == fingerprint {
                    retained = true
                    let scopes = [parentScope, hasScope ? candidate : nil].compactMap { $0 }
                    return Access(url: candidate, scopes: scopes)
                }
                foundDifferentContent = true
            } catch is CancellationError {
                if hasScope { candidate.stopAccessingSecurityScopedResource() }
                throw CancellationError()
            } catch {
                // Try the other saved references before requesting authorization again.
            }
            if hasScope { candidate.stopAccessingSecurityScopedResource() }
        }
        throw foundDifferentContent ? Failure.changed : Failure.unavailable
    }

    private static func fingerprint(of url: URL) throws -> Fingerprint {
        try Task.checkCancellation()
        var coordinationError: NSError?
        var outcome: Result<Fingerprint, Error>?
        NSFileCoordinator().coordinate(readingItemAt: url, options: [], error: &coordinationError) { coordinatedURL in
            outcome = Result {
                guard try coordinatedURL.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile == true else {
                    throw Failure.unavailable
                }
                let file = try FileHandle(forReadingFrom: coordinatedURL)
                defer { try? file.close() }
                var bytes: Int64 = 0
                var digest = SHA256()
                while let data = try file.read(upToCount: 1024 * 1024), !data.isEmpty {
                    try Task.checkCancellation()
                    bytes += Int64(data.count)
                    digest.update(data: data)
                }
                guard bytes > 0 else { throw Failure.unavailable }
                return Fingerprint(bytes: bytes, sha256: digest.finalize().map { String(format: "%02x", $0) }.joined())
            }
        }
        if let coordinationError { throw coordinationError }
        guard let outcome else { throw Failure.unavailable }
        return try outcome.get()
    }

    private static func resolve(_ bookmark: Data?) -> URL? {
        guard let bookmark else { return nil }
        var stale = false
        return try? URL(resolvingBookmarkData: bookmark, options: .withoutUI, bookmarkDataIsStale: &stale)
    }

    private static func relativePath(of url: URL, in directory: URL) -> String? {
        let prefix = directory.standardizedFileURL.path + "/"
        let path = url.standardizedFileURL.path
        guard path.hasPrefix(prefix) else { return nil }
        return String(path.dropFirst(prefix.count))
    }

    private static func childURL(_ relativePath: String, in directory: URL) -> URL? {
        guard !relativePath.isEmpty, !relativePath.hasPrefix("/"),
              !relativePath.split(separator: "/").contains(where: { $0 == ".." || $0 == "." }) else { return nil }
        return directory.appending(path: relativePath)
    }
}
