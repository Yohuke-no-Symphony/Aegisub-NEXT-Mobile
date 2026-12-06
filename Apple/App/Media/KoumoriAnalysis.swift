import AegiNextEngine
import AVFoundation
import Foundation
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

    @concurrent
    static func analyze(url: URL, trackID: CMPersistentTrackID,
                        progress: @escaping @Sendable (Double) -> Void) async throws -> KoumoriPrediction {
        guard let resources = Bundle.main.resourceURL else { throw CocoaError(.fileNoSuchFile) }
        let model = resources.appending(path: "Models/Koumori")
        let pcm = FileManager.default.temporaryDirectory.appending(path: "koumori-\(UUID()).f32")
        defer { try? FileManager.default.removeItem(at: pcm) }
        let samples = try await writePCM(url: url, trackID: trackID, to: pcm) { progress($0 * 0.12) }
        try Task.checkCancellation()
        return try await predict(model: model, pcm: pcm, sampleCount: samples) { progress(0.12 + 0.88 * $0) }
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
    static func predict(model: URL, pcm: URL, sampleCount: Int64,
                        progress: @escaping @Sendable (Double) -> Void) async throws -> KoumoriPrediction {
        let callbacks = KoumoriCallbacks(report: progress)
        return try await withTaskCancellationHandler {
            try Task.checkCancellation()
            var buffer = AegiNextBuffer()
            defer { aegnext_buffer_release(&buffer) }
            let status = withExtendedLifetime(callbacks) {
                aegnext_koumori_analyze(model.path, pcm.path, sampleCount,
                    Unmanaged.passUnretained(callbacks).toOpaque(), { context in
                        guard let context else { return 1 }
                        return Unmanaged<KoumoriCallbacks>.fromOpaque(context).takeUnretainedValue()
                            .cancelled.withLock { $0 ? 1 : 0 }
                    }, { context, fraction in
                        guard let context else { return }
                        Unmanaged<KoumoriCallbacks>.fromOpaque(context).takeUnretainedValue().report(fraction)
                    }, &buffer)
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
