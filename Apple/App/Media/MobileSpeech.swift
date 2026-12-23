import AegiNextEngine
import Foundation

nonisolated struct SpeechModel: Codable, Identifiable, Sendable {
    let kind: String
    let id: String
    let name: String
    let bytes: Int64
    let source: String
    let installed: Bool
    let selected: Bool
    var key: String { kind + "/" + id }
}

nonisolated struct SpeechRequest: Encodable, Sendable {
    var action: String
    var kind: String?
    var id: String?
    var paths: [String]?
    var mode: String?
    var pcm: String?
    var language: String?
    var start: Double?
    var end: Double?
    var speakerId: String?
    var intervals: [SpeechSegment]?
    var device: String?
    var library: String?
    var timing: [KoumoriPrediction.Segment]?
    var maximumSnapMilliseconds: Int?
    var modelIds: [String: String]?
}

nonisolated struct SpeechResponse: Decodable, Sendable {
    let rows: [SpeechSegment]?
    let models: [SpeechModel]?
    let requestedBackend: String?
    let backend: String?
    let fallbackReason: String?
}

nonisolated enum MobileSpeech {
    static var root: URL { URL.applicationSupportDirectory.appending(path: "AegiNext") }

    // The list request reads only the catalog and installed file metadata. Freeze it before queueing.
    static func selectedModelIDs(root: URL = MobileSpeech.root) throws -> [String: String] {
        let response = try invoke(.init(action: "list"), root: root, callbacks: KoumoriCallbacks { _ in })
        guard let models = response.models else { throw CocoaError(.fileReadCorruptFile) }
        var selected: [String: String] = [:]
        for row in models where row.installed && row.selected && row.kind != "encoder" {
            guard selected.updateValue(row.id, forKey: row.kind) == nil else { throw CocoaError(.fileReadCorruptFile) }
        }
        return selected
    }

    static func analyze(mode: String, pcm: URL, language: String, start: Double?, end: Double?, speakerId: String?,
                        intervals: [SpeechSegment]?, device: String, library: URL,
                        timing: [KoumoriPrediction.Segment]?, maximumSnapMilliseconds: Int, modelIDs: [String: String],
                        detail: @escaping @Sendable (String) -> Void,
                        progress: @escaping @Sendable (Double) -> Void) async throws -> [SpeechSegment] {
        detail(device)
        let request = SpeechRequest(action: "analyze", mode: mode, pcm: pcm.path, language: language,
                                    start: start, end: end, speakerId: speakerId, intervals: intervals,
                                    device: device, library: library.path, timing: timing,
                                    maximumSnapMilliseconds: maximumSnapMilliseconds, modelIds: modelIDs)
        let result = try await execute(request, progress: progress)
        let description = [result.requestedBackend, result.backend].compactMap { $0 }.joined(separator: " → ")
        detail([description, result.fallbackReason].compactMap { $0 }.joined(separator: " · "))
        guard let rows = result.rows else { throw CocoaError(.fileReadCorruptFile) }
        return rows
    }

    @concurrent
    static func execute(_ request: SpeechRequest, root: URL = MobileSpeech.root,
                        progress: @escaping @Sendable (Double) -> Void) async throws -> SpeechResponse {
        let callbacks = KoumoriCallbacks(report: progress)
        return try await withTaskCancellationHandler {
            try Task.checkCancellation()
            let result = try invoke(request, root: root, callbacks: callbacks)
            if Task.isCancelled {
                if request.mode == "speakers" { SpeechReview.removeExcerpts(result.rows ?? []) }
                throw CancellationError()
            }
            return result
        } onCancel: { callbacks.cancelled.withLock { $0 = true } }
    }

    private static func invoke(_ request: SpeechRequest, root: URL, callbacks: KoumoriCallbacks) throws -> SpeechResponse {
        let bytes = try JSONEncoder().encode(request)
        var buffer = AegiNextBuffer()
        defer { aegnext_buffer_release(&buffer) }
        let status = withExtendedLifetime(callbacks) {
            let context = Unmanaged.passUnretained(callbacks).toOpaque()
            return bytes.withUnsafeBytes { data in
                aegnext_speech_execute(root.path, data.bindMemory(to: UInt8.self).baseAddress, data.count, context, { ptr in
                    guard let ptr else { return 1 }
                    return Unmanaged<KoumoriCallbacks>.fromOpaque(ptr).takeUnretainedValue().cancelled.withLock { $0 ? 1 : 0 }
                }, { ptr, fraction in
                    guard let ptr else { return }
                    Unmanaged<KoumoriCallbacks>.fromOpaque(ptr).takeUnretainedValue().report(fraction)
                }, &buffer)
            }
        }
        if status == 2 { throw CancellationError() }
        let data = buffer.data.map { Data(bytes: $0, count: buffer.length) } ?? Data()
        guard status == 0 else { throw EngineError(message: String(decoding: data, as: UTF8.self)) }
        return try JSONDecoder().decode(SpeechResponse.self, from: data)
    }
}
