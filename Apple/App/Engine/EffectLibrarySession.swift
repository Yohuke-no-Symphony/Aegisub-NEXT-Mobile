import Foundation

actor EffectLibrarySession {
    let directory: URL
    private var engine: EngineSession?
    private var importStage: EffectLibraryStaging?
    private var previewID: String?

    init(directory: URL) {
        self.directory = directory
    }

    func read() throws -> EffectLibraryState {
        try core().query(request("effectLibrary"), as: EffectLibraryState.self)
    }

    func prepareImport(_ urls: [URL]) throws -> EffectLibraryImportPreview {
        try discardImport()
        let staging = try EffectLibraryStaging()
        var remaining = 1_024 * 1_024 * 1_024
        var paths: [String] = []
        for url in urls {
            let copied = try staging.copy(url, at: paths.count, remaining: remaining)
            paths.append(copied.file.path)
            remaining -= copied.count
        }
        var command = request("prepareEffectLibraryImport")
        command.paths = paths
        let preview = try core().query(command, as: EffectLibraryImportPreview.self)
        importStage = staging
        previewID = preview.id
        if Task.isCancelled {
            try discardImport()
            throw CancellationError()
        }
        return preview
    }

    func commitImport(_ id: String, decisions: [Int: EffectLibraryImportDecision]) throws -> EffectLibraryImportResult {
        var command = request("commitEffectLibraryImport")
        command.id = id
        command.decisions = Dictionary(uniqueKeysWithValues: decisions.map { (String($0.key), $0.value) })
        let response = try execute(command, as: EffectLibraryImportResult.self)
        switch response.status {
        case .committed:
            previewID = nil
            importStage = nil
        case .stale:
            previewID = response.preview?.id
        }
        return response
    }

    func discardImport() throws {
        guard let previewID else { return }
        defer {
            self.previewID = nil
            importStage = nil
        }
        var command = request("discardEffectLibraryImport")
        command.id = previewID
        _ = try core().request(command)
    }

    func export(styleIDs: [String], effectIDs: [String], includeFonts: Bool, revision: String) throws -> ExportedEffectLibrary {
        let staging = try EffectLibraryStaging()
        let file = staging.directory.appending(path: "AegiNext.aegilibrary")
        var command = request("exportEffectLibrary")
        command.path = file.path
        command.styleIds = styleIDs
        command.effectIds = effectIDs
        command.includeFonts = includeFonts
        command.revision = revision
        _ = try core().request(command)
        try Task.checkCancellation()
        return ExportedEffectLibrary(file: file, staging: staging)
    }

    func saveStyle(id: String?, name: String, changes: SubtitleAppearance) throws -> EffectLibraryState {
        var command = request("saveLibraryStyle")
        command.presetId = id
        command.name = name
        if changes != SubtitleAppearance() {
            command.style = changes
        }
        return try execute(command, as: EffectLibraryState.self)
    }

    func saveScript(id: String?, name: String, source: String, copy: Bool) throws -> EffectLibraryState {
        var command = request("saveLibraryEffect")
        command.presetId = id
        command.name = name
        command.source = source
        command.copy = copy
        return try execute(command, as: EffectLibraryState.self)
    }

    func delete(_ id: String, kind: EffectLibraryItemKind) throws -> EffectLibraryState {
        var command = request("deleteLibraryPreset")
        command.presetId = id
        command.itemKind = kind
        return try execute(command, as: EffectLibraryState.self)
    }

    private func core() throws -> EngineSession {
        if let engine { return engine }
        let engine = try EngineSession()
        self.engine = engine
        return engine
    }

    private func request(_ kind: String) -> EffectLibraryRequest {
        EffectLibraryRequest(kind: kind, directory: directory.path)
    }

    private func execute<Result: Decodable>(_ command: EffectLibraryRequest, as type: Result.Type) throws -> Result {
        try JSONDecoder().decode(type, from: core().request(command))
    }
}

struct ExportedEffectLibrary: Identifiable, Sendable {
    let file: URL
    fileprivate let staging: EffectLibraryStaging

    var id: URL { staging.directory }
}

private final class EffectLibraryStaging: Sendable {
    let directory: URL

    init() throws {
        directory = FileManager.default.temporaryDirectory.appending(path: "EffectLibrary-\(UUID().uuidString)", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
    }

    deinit {
        try? FileManager.default.removeItem(at: directory)
    }

    func copy(_ url: URL, at index: Int, remaining: Int) throws -> (file: URL, count: Int) {
        guard let fileLimit = EffectLibraryFileType.maximumBytes(for: url) else {
            throw EngineError(message: "请选择 AegiNext 资源或 ASS 文件。")
        }
        let maximumBytes = min(remaining, fileLimit)
        let folder = directory.appending(path: String(index), directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
        let target = folder.appending(component: url.lastPathComponent)
        let access = ScopedFileAccess(url)
        defer { withExtendedLifetime(access) {} }
        var coordinationError: NSError?
        var result: Result<Int, Error>?
        NSFileCoordinator().coordinate(readingItemAt: url, options: [], error: &coordinationError) { source in
            result = Result {
                let input = try FileHandle(forReadingFrom: source)
                defer { try? input.close() }
                guard FileManager.default.createFile(atPath: target.path, contents: nil) else {
                    throw CocoaError(.fileWriteUnknown)
                }
                let output = try FileHandle(forWritingTo: target)
                defer { try? output.close() }
                var written = 0
                while true {
                    try Task.checkCancellation()
                    guard let chunk = try input.read(upToCount: 65_536), !chunk.isEmpty else { break }
                    written += chunk.count
                    guard written <= maximumBytes else { throw EngineError(message: "所选文件超过资源包大小限制。") }
                    try output.write(contentsOf: chunk)
                }
                return written
            }
        }
        if let coordinationError { throw coordinationError }
        guard let result else { throw CocoaError(.fileReadUnknown) }
        return (target, try result.get())
    }
}
