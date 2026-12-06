import Foundation

extension WorkbenchSession {
    func prepareSubtitleImport(at url: URL) async -> SubtitleImportReview? {
        guard !isSavingProject else { return nil }
        do {
            let source = try engine()
            let project = try bytes()
            let destinationRevision = previewRevision
            let projectDirectory = projectDirectoryURL
            let projectAccess = projectDirectoryAccessURL
            let library = libraryDirectory.path
            let selectedTrack = trackID
            let format = url.pathExtension.lowercased()
            guard ["ass", "srt", "lrc"].contains(format) else {
                throw EngineError(message: "只支持导入 ASS、SRT 和 LRC 字幕文件。")
            }
            let name = url.deletingPathExtension().lastPathComponent
            let task = Task.detached(priority: .userInitiated) {
                let text = try SubtitleImportFile.read(url)
                try Task.checkCancellation()
                let preparation = try EngineSession()
                _ = try preparation.open(project)
                let scoped = projectAccess?.startAccessingSecurityScopedResource() == true
                defer { if scoped { projectAccess?.stopAccessingSecurityScopedResource() } }
                let details = try preparation.query(SubtitleImportRequest(kind: "prepareSubtitleImport", name: name,
                    format: format, text: text, trackId: selectedTrack, directory: library,
                    projectDirectory: projectDirectory?.path), as: SubtitleImportDetails.self)
                return (preparation, details)
            }
            let (preparation, details) = try await withTaskCancellationHandler {
                try await task.value
            } onCancel: {
                task.cancel()
            }
            try Task.checkCancellation()
            try validateSubtitleImportTarget(source, revision: destinationRevision)
            return SubtitleImportReview(fileName: url.lastPathComponent, details: details, target: source,
                                        preparation: preparation, revision: destinationRevision)
        } catch is CancellationError {
            return nil
        } catch {
            show(error)
            return nil
        }
    }

    func commitSubtitleImport(_ review: SubtitleImportReview) async throws {
        try validateSubtitleImportTarget(review.target, revision: review.revision)
        let task = Task.detached(priority: .userInitiated) {
            try review.preparation.request(SubtitleImportRequest(kind: "readPreparedSubtitleImport", id: review.id))
        }
        let project = try await withTaskCancellationHandler {
            try await task.value
        } onCancel: {
            task.cancel()
        }
        try Task.checkCancellation()
        try validateSubtitleImportTarget(review.target, revision: review.revision)
        guard performSceneRequest(SubtitleImportRequest(kind: "commitSubtitleImport", directory: libraryDirectory.path,
                                                        fingerprint: review.details.fingerprint, project: project)) else {
            let detail = errorMessage
            errorMessage = nil
            throw EngineError(message: detail ?? "字幕导入失败。")
        }
        if let selected = sceneClip(id: review.details.firstLayerId) {
            selectSceneClip(selected)
        }
    }

    private func validateSubtitleImportTarget(_ target: EngineSession, revision: UInt64) throws {
        guard !isSavingProject, !hasSubtitleDrafts, try engine() === target, previewRevision == revision else {
            throw EngineError(message: "工程内容已变化，请重新预览导入。")
        }
    }
}

struct SubtitleImportRequest: Encodable, Sendable {
    let kind: String
    var id: String?
    var name: String?
    var format: String?
    var text: String?
    var trackId: String?
    var directory: String?
    var projectDirectory: String?
    var fingerprint: String?
    var project: Data?
}

private enum SubtitleImportFile {
    static let maximumBytes = 16 * 1024 * 1024

    static func read(_ url: URL) throws -> String {
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        var coordinationError: NSError?
        var result: Result<String, Error>?
        NSFileCoordinator().coordinate(readingItemAt: url, options: [], error: &coordinationError) { source in
            result = Result {
                let file = try FileHandle(forReadingFrom: source)
                defer { try? file.close() }
                var data = Data()
                while data.count <= maximumBytes {
                    try Task.checkCancellation()
                    guard let chunk = try file.read(upToCount: min(65_536, maximumBytes + 1 - data.count)), !chunk.isEmpty else { break }
                    data.append(chunk)
                }
                guard data.count <= maximumBytes else { throw EngineError(message: "字幕文件超过 16 MiB。") }
                guard let text = String(data: data, encoding: .utf8) else {
                    throw EngineError(message: "字幕文件必须采用 UTF-8 编码。")
                }
                return text
            }
        }
        if let coordinationError { throw coordinationError }
        guard let result else { throw CocoaError(.fileReadUnknown) }
        return try result.get()
    }
}
