import AegiNextEngine
import AVFoundation
import Foundation
import OSLog
import Synchronization

struct KoumoriPrediction: Decodable, Sendable {
    struct Segment: Decodable, Sendable {
        let startSample: Int64
        let endSample: Int64
        let score: Double
    }

    struct Boundary: Decodable, Sendable {
        let sample: Int64
        let kind: Kind

        enum Kind: String, Decodable, Sendable { case start, end }
    }

    let modelId: String
    let sampleRate: Int
    let segments: [Segment]
    let boundaries: [Boundary]
    let backend: String?
    let requestedBackend: String?
    let fallbackReason: String?
    let encoderVariant: String?
    let encoderProfile: String?
    let reusedSession: Bool?
    let timingsMilliseconds: [String: Double]?
}

private final class KoumoriCallbacks: Sendable {
    let cancelled = Mutex(false)
    let report: @Sendable (Double) -> Void

    init(report: @escaping @Sendable (Double) -> Void) {
        self.report = report
    }
}

enum KoumoriAnalysis {
    static let sampleRate = 16_000
    private static let logger = Logger(subsystem: "com.yosymph.aeginext.mobile", category: "Koumori")

    @concurrent
    static func analyze(url: URL, trackID: CMPersistentTrackID, session: KoumoriAnalysisSession,
                        progress: @escaping @Sendable (Double) -> Void) async throws -> KoumoriPrediction {
        guard let resources = Bundle.main.resourceURL else { throw CocoaError(.fileNoSuchFile) }
        let model = resources.appending(path: "Models/Koumori")
        let pcm = FileManager.default.temporaryDirectory.appending(path: "koumori-\(UUID()).f32")
        defer { try? FileManager.default.removeItem(at: pcm) }
        let started = DispatchTime.now().uptimeNanoseconds
        let samples = try await writePCM(url: url, trackID: trackID, to: pcm) { progress($0 * 0.12) }
        try Task.checkCancellation()
        let decoded = DispatchTime.now().uptimeNanoseconds
        let prediction = try await predict(model: model, pcm: pcm, sampleCount: samples, session: session) { progress(0.12 + 0.88 * $0) }
        let duration = Double(DispatchTime.now().uptimeNanoseconds - started) / 1_000_000
        let decodeTime = Double(decoded - started) / 1_000_000
        let metrics = (prediction.timingsMilliseconds ?? [:]).sorted { $0.key < $1.key }
            .map { "\($0.key)=\($0.value)" }.joined(separator: " ")
        logger.info("Koumori model=\(prediction.modelId, privacy: .public) backend=\(prediction.backend ?? "cpu", privacy: .public) requested=\(prediction.requestedBackend ?? "cpu", privacy: .public) variant=\(prediction.encoderVariant ?? "original", privacy: .public) reused=\(prediction.reusedSession ?? false) samples=\(samples) decodeMs=\(decodeTime) totalMs=\(duration) \(metrics, privacy: .public)")
        if let reason = prediction.fallbackReason {
            logger.notice("Koumori CPU fallback: \(reason, privacy: .public)")
        }
        if let profile = prediction.encoderProfile {
            logger.info("Koumori encoder profile: \(profile, privacy: .public)")
        }
        return prediction
    }

    @concurrent
    static func writePCM(url: URL, trackID: CMPersistentTrackID, to pcm: URL,
                         progress: @escaping @Sendable (Double) -> Void) async throws -> Int64 {
        try Data().write(to: pcm, options: .withoutOverwriting)
        let file = try FileHandle(forWritingTo: pcm)
        defer { try? file.close() }
        var written = 0
        var sampleCount = 0
        var reported = 0.0
        _ = try await WaveformReader.decode(url: url, trackID: trackID, range: nil, sampleRate: sampleRate) { duration in
            sampleCount = Int((duration * Double(sampleRate)).rounded())
            try file.truncate(atOffset: 0)
            try file.truncate(atOffset: UInt64(sampleCount) * 4)
            written = 0
        } consume: { start, _, buffer in
            let first = max(start, written, 0)
            let end = min(sampleCount, start + buffer.count)
            guard first < end else { return }
            try file.seek(toOffset: UInt64(first) * 4)
            try buffer.withUnsafeBytes { bytes in
                let range = (first - start) * 4..<(end - start) * 4
                try file.write(contentsOf: bytes[range])
            }
            written = end
            let fraction = Double(end) / Double(sampleCount)
            if fraction >= reported + 0.01 {
                reported = fraction
                progress(fraction)
            }
        }
        guard written > 0 else { throw MediaError.unableToRead }
        return Int64(sampleCount)
    }

    @concurrent
    static func predict(model: URL, pcm: URL, sampleCount: Int64, session: KoumoriAnalysisSession? = nil,
                        progress: @escaping @Sendable (Double) -> Void) async throws -> KoumoriPrediction {
        let callbacks = KoumoriCallbacks(report: progress)
        return try await withTaskCancellationHandler {
            try Task.checkCancellation()
            var buffer = AegiNextBuffer()
            defer { aegnext_buffer_release(&buffer) }
            let status = withExtendedLifetime(callbacks) {
                let context = Unmanaged.passUnretained(callbacks).toOpaque()
                let cancel: @convention(c) (UnsafeMutableRawPointer?) -> Int32 = { context in
                    guard let context else { return 1 }
                    return Unmanaged<KoumoriCallbacks>.fromOpaque(context).takeUnretainedValue()
                        .cancelled.withLock { $0 ? 1 : 0 }
                }
                let report: @convention(c) (UnsafeMutableRawPointer?, Double) -> Void = { context, fraction in
                    guard let context else { return }
                    Unmanaged<KoumoriCallbacks>.fromOpaque(context).takeUnretainedValue().report(fraction)
                }
                if let session {
                    return withExtendedLifetime(session) {
                        aegnext_koumori_session_analyze(session.handle, model.path, pcm.path, sampleCount, context, cancel, report, &buffer)
                    }
                }
                return aegnext_koumori_analyze(model.path, pcm.path, sampleCount, context, cancel, report, &buffer)
            }
            if status == 2 || Task.isCancelled { throw CancellationError() }
            let data = buffer.data.map { Data(bytes: $0, count: buffer.length) } ?? Data()
            guard status == 0 else {
                throw EngineError(message: String(data: data, encoding: .utf8) ?? "Koumori 分析失败。")
            }
            let prediction = try JSONDecoder().decode(KoumoriPrediction.self, from: data)
            guard prediction.sampleRate == sampleRate else {
                throw EngineError(message: "Koumori 返回了不兼容的采样率。")
            }
            return prediction
        } onCancel: {
            callbacks.cancelled.withLock { $0 = true }
        }
    }
}
