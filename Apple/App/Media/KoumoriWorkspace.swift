import AVFoundation
import Foundation
import Observation

struct KoumoriBoundaries {
    let starts: [Double]
    let ends: [Double]

    init(_ prediction: KoumoriPrediction) {
        func times(_ kind: KoumoriPrediction.Boundary.Kind) -> [Double] {
            prediction.boundaries.compactMap { boundary in
                boundary.kind == kind ? Double(boundary.sample) / Double(prediction.sampleRate) : nil
            }.sorted()
        }
        starts = times(.start)
        ends = times(.end)
    }
}

@MainActor
@Observable
final class KoumoriWorkspace {
    private(set) var generation = UUID()
    let speech = SpeechReviewWorkspace()
    @ObservationIgnored private var pcm: SpeechPCM?
    private(set) var taskID: UUID?
    private(set) var prediction: KoumoriPrediction?
    @ObservationIgnored private var alignmentPrediction: KoumoriPrediction?

    func alignedTiming(for session: KoumoriAnalysisSession, input: SpeechPCM,
                       progress: @escaping @Sendable (Double) -> Void) async throws -> KoumoriPrediction {
        if session === analysisSession, let alignmentPrediction {
            return alignmentPrediction
        }
        let value = try await KoumoriAnalysis.analyze(input: input, session: session, progress: progress)
        try Task.checkCancellation()
        if session === analysisSession && input === pcm {
            alignmentPrediction = value
        }
        return value
    }
    private(set) var predictionID: UUID?
    private(set) var boundaries: KoumoriBoundaries?
    @ObservationIgnored private var analysisSession: KoumoriAnalysisSession?

    var job: MobileTask? { taskID.flatMap(MobileTaskCenter.shared.entry) }

    func reset(releaseAnalyzer: Bool = false) {
        if let taskID { MobileTaskCenter.shared.cancel(taskID) }
        speech.reset()
        pcm = nil
        generation = UUID()
        taskID = nil
        prediction = nil
        alignmentPrediction = nil
        predictionID = nil
        boundaries = nil
        if releaseAnalyzer { analysisSession = nil }
    }

    func audio(source: URL, trackID: CMPersistentTrackID, progress: @escaping MobileTaskCenter.Reporter) async throws -> SpeechPCM {
        if let pcm, pcm.matches(source: source, trackID: trackID) {
            progress(1)
            return pcm
        }
        let generation = generation
        let decoded = try await SpeechPCM(source: source, trackID: trackID, progress: progress)
        try Task.checkCancellation()
        guard generation == self.generation, decoded.matches(source: source, trackID: trackID) else { throw CancellationError() }
        alignmentPrediction = nil
        pcm = decoded
        return decoded
    }

    func analyze(url: URL?, trackID: CMPersistentTrackID?, force: Bool = false) {
        guard let url, let trackID, force || prediction == nil, job?.state.isActive != true else { return }
        let generation = generation
        let preference = KoumoriAnalysisSession.preference
        let session = Result { try currentAnalysisSession() }
        taskID = MobileTaskCenter.shared.submit(kind: .koumoriAnalysis, resource: generation.uuidString,
                                               title: url.lastPathComponent) { [weak self] _, progress in
            guard let self, generation == self.generation else { throw CancellationError() }
            if let taskID { MobileTaskCenter.shared.reportDetail(taskID, preference) }
            let session = try session.get()
            let input = try await audio(source: url, trackID: trackID) { progress(0.12 * $0) }
            let value = try await KoumoriAnalysis.analyze(input: input, session: session) { progress(0.12 + 0.88 * $0) }
            try Task.checkCancellation()
            guard self.generation == generation, input.matches(source: url, trackID: trackID) else { throw CancellationError() }
            if let taskID, let backend = value.backend {
                let device = [value.requestedBackend, backend].compactMap { $0 }.joined(separator: " → ")
                MobileTaskCenter.shared.reportDetail(taskID, [device, value.fallbackReason].compactMap { $0 }.joined(separator: " · "))
            }
            self.boundaries = KoumoriBoundaries(value)
            self.prediction = value
            self.alignmentPrediction = value
            self.predictionID = taskID
            return nil
        }
    }

    func currentAnalysisSession() throws -> KoumoriAnalysisSession {
        if let analysisSession, analysisSession.matchesPreferences { return analysisSession }
        let session = try KoumoriAnalysisSession()
        alignmentPrediction = nil
        analysisSession = session
        return session
    }

    func releaseCachedAnalyzer() {
        analysisSession?.releaseIdle()
    }
}

extension MediaSession {
    func analyzeTiming() {
        koumori.analyze(url: sourceURL, trackID: selectedAudioTrackID)
    }
}

extension MobileSettings {
    var koumoriSnapEnabled: Bool {
        get { value("Koumori.Enabled")?.boolean == true && value("Koumori.SnapEnabled")?.boolean == true }
        set {
            if newValue { set("Koumori.Enabled", .bool(true)) }
            set("Koumori.SnapEnabled", .bool(newValue))
        }
    }

    var koumoriSnapMilliseconds: Int {
        get { min(1000, max(1, value("Koumori.MaximumSnapMilliseconds")?.integer ?? 250)) }
        set { set("Koumori.MaximumSnapMilliseconds", .number(Double(min(1000, max(1, newValue))))) }
    }
}
