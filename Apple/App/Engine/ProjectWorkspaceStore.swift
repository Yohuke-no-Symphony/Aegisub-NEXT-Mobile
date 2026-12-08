import CryptoKit
import Foundation

actor ProjectWorkspaceStore {
    static let shared = ProjectWorkspaceStore()

    struct Location: Sendable {
        let projectId: String
        let project: URL?
        let directoryAccess: URL?
        let privateDirectory: URL

        var fileName: String { project?.lastPathComponent ?? "draft.aeginext" }
        var canAccessSidecar: Bool { project != nil && directoryAccess != nil }
        var localFile: URL {
            let identity = projectId + "\n" + (project?.standardizedFileURL.path ?? "draft")
            let key = SHA256.hash(data: Data(identity.utf8)).map { String(format: "%02x", $0) }.joined()
            return privateDirectory.appending(path: "project-user-state/\(key).json")
        }
    }

    struct ReadResult: Sendable {
        let state: ProjectWorkspaceState
        let hasSavedState: Bool
    }

    private struct ReadRequest: Encodable {
        let kind = "readProjectWorkspaceState"
        let fileName: String
        let projectId: String
        let content: Data?
    }

    private struct Response: Decodable {
        let state: ProjectWorkspaceState?
        let legacyState: ProjectWorkspaceState?
    }

    private struct WriteRequest: Encodable {
        let kind = "writeProjectWorkspaceState"
        let fileName: String
        let projectId: String
        let content: Data?
        let state: ProjectWorkspaceState
        let fields: Set<ProjectWorkspaceState.Field>?
    }

    private struct WriteResult: Decodable {
        let content: Data
    }

    private struct LocalState: Codable {
        let schemaVersion: Int
        let state: ProjectWorkspaceState
        let pending: Set<ProjectWorkspaceState.Field>
    }

    private struct MigratedRequest: Encodable {
        let kind = "markProjectWorkspaceStateMigrated"
        let projectId: String
    }

    func read(_ location: Location, engine: EngineSession) -> ReadResult {
        let local = readLocal(location)
        let remote: Response?
        do {
            let bytes = try readSidecar(location)
            remote = try engine.query(ReadRequest(fileName: location.fileName, projectId: location.projectId,
                                                  content: bytes), as: Response.self)
        } catch {
            NSLog("AegiNext project workspace read: %@", error.localizedDescription)
            remote = try? engine.query(ReadRequest(fileName: location.fileName, projectId: location.projectId,
                                                   content: nil), as: Response.self)
        }
        var state = remote?.state ?? local?.state ?? remote?.legacyState ?? ProjectWorkspaceState()
        let hasSavedState = remote?.state != nil || local != nil
        if let local {
            state.merge(local.state, fields: local.pending)
        }
        if hasSavedState {
            if let pending = local?.pending, !pending.isEmpty, location.canAccessSidecar {
                write(state, fields: pending, to: location, engine: engine)
            } else {
                markMigrated(location, engine: engine)
            }
        }
        return ReadResult(state: state, hasSavedState: hasSavedState)
    }

    func write(_ value: ProjectWorkspaceState, fields: Set<ProjectWorkspaceState.Field>,
               to location: Location, engine: EngineSession) {
        let local = readLocal(location)
        var state = local?.state ?? value
        state.merge(value, fields: fields)
        let pending = fields.union(local?.pending ?? [])

        do {
            if location.canAccessSidecar, let directory = location.directoryAccess {
                let scope = ScopedFileAccess(directory)
                try withExtendedLifetime(scope) {
                    try coordinate(directory, forWriting: true) { coordinatedDirectory in
                        let sidecar = sidecar(in: coordinatedDirectory)
                        let bytes = try dataIfPresent(sidecar)
                        let output = try JSONDecoder().decode(WriteResult.self, from: engine.request(
                            WriteRequest(fileName: location.fileName, projectId: location.projectId, content: bytes,
                                         state: state, fields: bytes == nil ? nil : pending)))
                        try FileManager.default.createDirectory(at: sidecar.deletingLastPathComponent(), withIntermediateDirectories: true)
                        try output.content.write(to: sidecar, options: .atomic)
                        let stored = try engine.query(ReadRequest(fileName: location.fileName, projectId: location.projectId,
                                                                  content: output.content), as: Response.self)
                        state = stored.state ?? state
                    }
                }
                try writeLocal(state, pending: [], to: location)
            } else {
                try writeLocal(state, pending: pending, to: location)
            }
            markMigrated(location, engine: engine)
        } catch {
            do {
                try writeLocal(state, pending: pending, to: location)
                markMigrated(location, engine: engine)
            } catch {
                NSLog("AegiNext project workspace write: %@", error.localizedDescription)
            }
        }
    }

    private func markMigrated(_ location: Location, engine: EngineSession) {
        _ = try? engine.request(MigratedRequest(projectId: location.projectId))
    }

    private func dataIfPresent(_ file: URL) throws -> Data? {
        do {
            let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
            guard size <= 16 * 1024 * 1024 else { throw CocoaError(.fileReadTooLarge) }
            return try Data(contentsOf: file)
        } catch let error as CocoaError where error.code == .fileReadNoSuchFile || error.code == .fileNoSuchFile {
            return nil
        }
    }

    private func sidecar(in directory: URL) -> URL {
        directory.appending(path: ".aegn", directoryHint: .isDirectory)
            .appending(path: "config.user.json", directoryHint: .notDirectory)
    }

    private func readSidecar(_ location: Location) throws -> Data? {
        guard location.canAccessSidecar, let directory = location.directoryAccess else { return nil }
        let scope = ScopedFileAccess(directory)
        return try withExtendedLifetime(scope) {
            try coordinate(directory, forWriting: false) { try dataIfPresent(sidecar(in: $0)) }
        }
    }

    private func readLocal(_ location: Location) -> LocalState? {
        guard let bytes = try? dataIfPresent(location.localFile),
              let local = try? JSONDecoder().decode(LocalState.self, from: bytes), local.schemaVersion == 1 else { return nil }
        return local
    }

    private func writeLocal(_ state: ProjectWorkspaceState, pending: Set<ProjectWorkspaceState.Field>,
                            to location: Location) throws {
        let file = location.localFile
        try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try JSONEncoder().encode(LocalState(schemaVersion: 1, state: state, pending: pending)).write(to: file, options: .atomic)
    }

    private func coordinate<T>(_ directory: URL, forWriting: Bool, action: (URL) throws -> T) throws -> T {
        let coordinator = NSFileCoordinator()
        var coordinationError: NSError?
        var result: Result<T, Error>?
        if forWriting {
            coordinator.coordinate(writingItemAt: directory, options: .forMerging, error: &coordinationError) { url in
                result = Result { try action(url) }
            }
        } else {
            coordinator.coordinate(readingItemAt: directory, options: [], error: &coordinationError) { url in
                result = Result { try action(url) }
            }
        }
        if let coordinationError { throw coordinationError }
        guard let result else { throw CocoaError(forWriting ? .fileWriteUnknown : .fileReadUnknown) }
        return try result.get()
    }
}
