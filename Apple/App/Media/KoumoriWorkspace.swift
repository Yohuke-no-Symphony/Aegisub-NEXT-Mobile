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
    private(set) var taskID: UUID?
    private(set) var prediction: KoumoriPrediction?
    private(set) var boundaries: KoumoriBoundaries?
    @ObservationIgnored private var analysisSession: KoumoriAnalysisSession?

    var job: MobileTask? { taskID.flatMap(MobileTaskCenter.shared.entry) }

    func reset(releaseAnalyzer: Bool = false) {
        if let taskID { MobileTaskCenter.shared.cancel(taskID) }
        generation = UUID()
        taskID = nil
        prediction = nil
        boundaries = nil
        if releaseAnalyzer { analysisSession = nil }
    }

    func analyze(url: URL?, trackID: CMPersistentTrackID?) {
        guard let url, let trackID, prediction == nil, job?.state.isActive != true else { return }
        let generation = generation
        taskID = MobileTaskCenter.shared.submit(kind: .koumoriAnalysis, resource: generation.uuidString,
                                               title: url.lastPathComponent) { [weak self] _, progress in
            guard let session = try self?.currentAnalysisSession() else { throw CancellationError() }
            let value = try await KoumoriAnalysis.analyze(url: url, trackID: trackID, session: session, progress: progress)
            try Task.checkCancellation()
            guard let self, self.generation == generation else { throw CancellationError() }
            self.boundaries = KoumoriBoundaries(value)
            self.prediction = value
            return nil
        }
    }

    private func currentAnalysisSession() throws -> KoumoriAnalysisSession {
        if let analysisSession { return analysisSession }
        let session = try KoumoriAnalysisSession()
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
