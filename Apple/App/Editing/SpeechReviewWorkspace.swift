import AVFoundation
import Observation

enum SpeechMode: String, CaseIterable, Identifiable {
    case timing, speakers, transcription

    var id: Self { self }

    var title: String {
        switch self {
        case .timing: String(localized: "自动打轴")
        case .speakers: String(localized: "多人声")
        case .transcription: String(localized: "转写")
        }
    }
}

struct SpeechIdentity: Decodable, Identifiable, Hashable {
    let id: UUID
    let name: String
    let color: String

    init(id: UUID, name: String, color: String) {
        self.id = id
        self.name = name
        self.color = color
    }

    init(_ role: VoiceRole) {
        self.init(id: role.id, name: role.name, color: role.color)
    }
}

@MainActor
@Observable
final class SpeechCandidate: Identifiable {
    let id: UUID
    let source: SpeechSegment
    let originalStart: MediaTimestamp
    let originalEnd: MediaTimestamp
    let group: String?
    var start: String
    var end: String
    var text: String
    var speaker: SpeechIdentity?
    var included = true
    var reviewed = false
    var individual = false
    var generated = false

    init(_ source: SpeechSegment, start: MediaTimestamp, end: MediaTimestamp, speaker: SpeechIdentity? = nil) {
        self.source = source
        id = UUID(uuidString: source.id) ?? UUID()
        originalStart = start
        originalEnd = end
        self.start = start.display
        self.end = end.display
        text = source.text
        self.speaker = speaker
        group = source.groupId
        reviewed = source.reviewReason == nil && speaker != nil && source.tooShort != true
        if speaker != nil { included = reviewed }
    }

    var interval: KoumoriTimingInterval? {
        guard let a = start == originalStart.display ? originalStart : MediaTimestamp.parse(start),
              let b = end == originalEnd.display ? originalEnd : MediaTimestamp.parse(end),
              a.seconds >= 0, b.seconds > a.seconds else { return nil }
        return .init(start: a, end: b, id: id, text: text,
                     speakerId: speaker?.id, speakerName: speaker?.name, speakerColor: speaker?.color)
    }

    var tooShort: Bool {
        guard let interval else { return true }
        if interval.start == originalStart, interval.end == originalEnd, let value = source.tooShort { return value }
        return interval.end.seconds - interval.start.seconds + 1e-9 < 0.15
    }

    var isolatedPath: String? {
        guard let path = source.isolatedAudioPath,
              source.speakerId.flatMap(UUID.init(uuidString:)) == speaker?.id,
              start == originalStart.display, end == originalEnd.display else { return nil }
        return path
    }

    var reviewMessage: String? {
        guard speaker != nil else { return nil }
        if tooShort { return String(localized: "片段过短，请调整时间。") }
        guard !reviewed else { return nil }
        switch source.reviewReason {
        case "speaker_identity_conflict": return String(localized: "说话人识别结果冲突，请单独确认。")
        case "speaker_reference_unavailable": return String(localized: "缺少可用的声样，请单独确认。")
        case "speaker_fragment": return String(localized: "短发言须单独确认。")
        default: return String(localized: "请确认说话人。")
        }
    }

    func assign(_ role: SpeechIdentity, individual: Bool) {
        guard !generated, !tooShort else { return }
        if !individual {
            guard !self.individual, !(reviewed && speaker?.id == role.id), source.canReviewTogether == true,
                  let interval, interval.end.seconds - interval.start.seconds + 1e-9 >= 0.5,
                  source.recognizedSpeakerId.flatMap(UUID.init(uuidString:)).map({ $0 == role.id }) ?? true else { return }
        }
        speaker = role
        reviewed = true
        self.individual = individual
        included = true
    }

    func audioSegment(offset: Double) -> SpeechSegment? {
        guard let interval else { return nil }
        var segment = source
        segment.id = id.uuidString
        segment.start = interval.start.seconds + offset
        segment.end = interval.end.seconds + offset
        segment.text = text
        segment.isolatedAudioPath = isolatedPath
        return segment
    }
}

@MainActor
@Observable
final class SpeechReview {
    let mode: SpeechMode
    var candidates: [SpeechCandidate] = []
    var filter: UUID? { didSet { rebuildTimeline() } }
    private(set) var timeline: SpeechTimeline?

    func rebuildTimeline() {
        if mode == .speakers { timeline = SpeechTimeline(filtered) }
    }
    var focus: UUID?
    private(set) var revision: UInt64?
    private(set) var generation: UUID?

    init(_ mode: SpeechMode) { self.mode = mode }

    isolated deinit {
        if mode == .speakers { Self.removeExcerpts(candidates.map(\.source)) }
    }

    var filtered: [SpeechCandidate] {
        guard let filter else { return candidates }
        return candidates.filter { $0.speaker?.id == filter }
    }

    var selected: [SpeechCandidate] { filtered.filter { $0.included && !$0.generated } }

    var identities: [SpeechIdentity] {
        var seen: Set<UUID> = []
        return candidates.compactMap(\.speaker).filter { seen.insert($0.id).inserted }
    }

    func isCurrent(_ session: WorkbenchSession) -> Bool {
        revision == session.previewRevision && generation == session.media.koumori.generation
    }

    func load(_ rows: [SpeechCandidate], generation: UUID, revision: UInt64) {
        if mode == .speakers { Self.removeExcerpts(candidates.map(\.source)) }
        self.generation = generation
        self.revision = revision
        candidates = rows
        filter = nil
        focus = nil
    }

    nonisolated static func removeExcerpts(_ segments: [SpeechSegment]) {
        let root = FileManager.default.temporaryDirectory.resolvingSymlinksInPath().standardizedFileURL
        var directories = Set<URL>()
        for segment in segments {
            guard let path = segment.isolatedAudioPath, let id = UUID(uuidString: segment.id) else { continue }
            let file = URL(filePath: path).resolvingSymlinksInPath().standardizedFileURL
            let directory = file.deletingLastPathComponent()
            guard directory.deletingLastPathComponent().path == root.path,
                  directory.lastPathComponent.hasPrefix("aeginext-voices-"),
                  file.lastPathComponent.lowercased() == id.uuidString.lowercased() + ".wav" else { continue }
            try? FileManager.default.removeItem(at: file)
            directories.insert(directory)
        }
        for directory in directories where (try? FileManager.default.contentsOfDirectory(atPath: directory.path))?.isEmpty == true {
            try? FileManager.default.removeItem(at: directory)
        }
    }

    func clear() {
        if mode == .speakers { Self.removeExcerpts(candidates.map(\.source)) }
        generation = nil
        revision = nil
        candidates = []
        filter = nil
        focus = nil
    }

    func assignGroup(of row: SpeechCandidate, to role: SpeechIdentity) {
        guard let group = row.group else { return }
        for candidate in candidates where candidate.group == group {
            candidate.assign(role, individual: false)
        }
        if let filter, !candidates.contains(where: { $0.speaker?.id == filter }) { self.filter = nil }
        rebuildTimeline()
    }

    func apply(_ session: WorkbenchSession) throws {
        let rows = selected
        let intervals = rows.compactMap(\.interval)
        guard let generation, let revision, !rows.isEmpty, intervals.count == rows.count,
              intervals.allSatisfy({ $0.end.seconds <= session.media.duration - session.playbackOffset + 0.000_063 }) else {
            throw EngineError(message: String(localized: "请检查所选字幕的入点和出点。"))
        }
        if mode == .speakers && rows.contains(where: { $0.tooShort || !$0.reviewed || $0.speaker == nil }) {
            throw EngineError(message: String(localized: "请先确认说话人并检查过短的片段。"))
        }
        try session.applyKoumoriIntervals(intervals, generation: generation, revision: revision,
                                          name: mode == .timing ? "Koumori" : mode.title)
        for row in rows {
            row.generated = true
            row.included = false
        }
        self.revision = session.previewRevision
    }

    func mergeText(_ segments: [SpeechSegment], into selected: [SpeechCandidate]) throws {
        let updates = Dictionary(grouping: segments, by: { UUID(uuidString: $0.id) })
        guard segments.count == selected.count, selected.allSatisfy({ updates[$0.id]?.count == 1 }) else {
            throw EngineError(message: String(localized: "转写结果与所选字幕不匹配。"))
        }
        for row in selected {
            if let value = updates[row.id]?.first { row.text = value.text }
        }
    }
}

@MainActor
@Observable
final class SpeechReviewWorkspace {
    let timing = SpeechReview(.timing)
    let speakers = SpeechReview(.speakers)
    let transcription = SpeechReview(.transcription)
    var mode = SpeechMode.timing
    var language = "auto"
    var target: UUID?
    var useSelection = false
    var showTimeline = true
    var presentationRequest = UUID()
    var taskID: UUID?
    var timingRevision: UInt64?
    private var loadedTimingID: UUID?
    var roles: [SpeechIdentity] = []
    @ObservationIgnored private var isolatedPlayer: AVAudioPlayer?

    var current: SpeechReview {
        switch mode {
        case .timing: timing
        case .speakers: speakers
        case .transcription: transcription
        }
    }

    var job: MobileTask? { taskID.flatMap(MobileTaskCenter.shared.entry) }

    func reset() {
        if let taskID { MobileTaskCenter.shared.cancel(taskID) }
        stopAudition()
        timing.clear()
        speakers.clear()
        transcription.clear()
        timingRevision = nil
        loadedTimingID = nil
        taskID = nil
        useSelection = false
        target = nil
    }

    func selectOnTimeline(_ item: SpeechTimelineItem, session: WorkbenchSession) {
        guard speakers.isCurrent(session) else { return }
        mode = .speakers
        speakers.focus = item.id
        session.seek(item.start)
        presentationRequest = UUID()
    }

    func stopAudition() {
        isolatedPlayer?.stop()
        isolatedPlayer = nil
    }

    func auditionIsolated(_ path: String, session: WorkbenchSession) {
        session.media.pause()
        stopAudition()
        do {
            let player = try AVAudioPlayer(contentsOf: URL(fileURLWithPath: path))
            guard player.play() else { throw MediaError.unableToRead }
            isolatedPlayer = player
        } catch { session.show(error) }
    }

    func loadTiming(_ session: WorkbenchSession) {
        let workspace = session.media.koumori
        guard let prediction = workspace.prediction, let id = workspace.predictionID, loadedTimingID != id else { return }
        loadedTimingID = id
        let offset = session.snapshot?.media?.playbackOrigin
        let rows = prediction.segments.compactMap { segment -> SpeechCandidate? in
            func timestamp(_ sample: Int64) -> MediaTimestamp {
                let shift = offset.map { time in
                    if let scale = CMTimeScale(exactly: time.denominator), scale > 0 {
                        return CMTime(value: time.numerator, timescale: scale)
                    }
                    return CMTime(seconds: time.seconds, preferredTimescale: 1_000_000_000)
                } ?? .zero
                let result = CMTimeSubtract(CMTime(value: sample, timescale: CMTimeScale(prediction.sampleRate)), shift)
                return MediaTimestamp(numerator: max(0, result.value), denominator: Int64(result.timescale))
            }
            let start = timestamp(segment.startSample)
            let end = timestamp(segment.endSample)
            guard end.seconds > start.seconds else { return nil }
            let source = SpeechSegment(id: UUID().uuidString, start: start.seconds + session.playbackOffset,
                                       end: end.seconds + session.playbackOffset, score: segment.score, text: "")
            return SpeechCandidate(source, start: start, end: end)
        }
        timing.load(rows, generation: workspace.generation, revision: timingRevision ?? session.previewRevision)
        timingRevision = nil
    }

    func projectedRows(_ segments: [SpeechSegment], mode: SpeechMode, offset: Double) -> [SpeechCandidate] {
        var groups: [String: SpeechIdentity] = [:]
        return segments.compactMap { segment in
            guard segment.start.isFinite, segment.end.isFinite, segment.end > max(offset, segment.start) else { return nil }
            var identity: SpeechIdentity?
            if mode == .speakers {
                let key = segment.speakerId ?? segment.groupId ?? segment.id
                if groups[key] == nil {
                    let id = UUID(uuidString: key) ?? UUID()
                    let profile = roles.first(where: { $0.id == id })
                    let name = segment.speakerName ?? profile?.name ?? String(localized: "说话人") + " \(groups.count + 1)"
                    groups[key] = SpeechIdentity(id: id, name: name, color: segment.speakerColor ?? profile?.color ?? "#648ACB")
                }
                identity = groups[key]
            }
            let row = SpeechCandidate(segment, start: .init(seconds: max(0, segment.start - offset)),
                                      end: .init(seconds: segment.end - offset), speaker: identity)
            if mode == .speakers && segment.speakerId.flatMap(UUID.init(uuidString:)) == nil {
                row.reviewed = false
                row.included = false
            }
            return row
        }
    }

    func analyze(_ session: WorkbenchSession, fill: Bool = false) {
        let workspace = session.media.koumori
        guard let source = session.media.sourceURL, let track = session.media.selectedAudioTrackID,
              workspace.job?.state.isActive != true, job?.state.isActive != true, !session.hasSubtitleDrafts,
              !session.isSavingProject else { return }
        let review = current
        let generation = workspace.generation
        let revision = session.previewRevision
        let offset = session.playbackOffset
        if mode == .timing && !fill {
            timingRevision = revision
            workspace.analyze(url: source, trackID: track, force: true)
            return
        }
        let selection = useSelection && !fill ? session.playbackRange?.mediaRange(offset: offset, duration: session.media.duration) : nil
        guard !useSelection || fill || selection != nil else {
            session.errorMessage = String(localized: "请先在时间线上选择播放区间。")
            return
        }
        let rows = fill ? review.selected : []
        let intervals = rows.compactMap { $0.audioSegment(offset: offset) }
        guard !fill || (review.isCurrent(session) && !rows.isEmpty && intervals.count == rows.count &&
                        intervals.allSatisfy({ $0.start >= 0 && $0.end <= session.media.duration + 0.000_063 })) else {
            session.errorMessage = String(localized: "请检查所选字幕的入点和出点。")
            return
        }
        let operation = fill ? "fill" : mode.rawValue
        let speaker = mode == .speakers ? target?.uuidString : nil
        let language = language
        let device = UserDefaults.standard.string(forKey: operation == "speakers" ? "speech.speakers" : "speech.whisper") ?? "auto"
        let selectionIDs = Result { try MobileSpeech.selectedModelIDs() }
        let library = session.libraryDirectory
        let snap = MobileSettings.shared.koumoriSnapMilliseconds
        let timingDevice = KoumoriAnalysisSession.preference
        let align = operation == "speakers" && MobileSettings.shared.value("Koumori.Enabled")?.boolean != false
        let timingSession = align ? Result { try workspace.currentAnalysisSession() } : nil
        let title = (fill ? String(localized: "转写所选") : mode.title) + " · " + source.lastPathComponent
        taskID = MobileTaskCenter.shared.submit(kind: .speechAnalysis, resource: generation.uuidString,
                                               title: title) { [weak self, weak session] _, progress in
            guard let self, let session, generation == workspace.generation, let id = self.taskID else { throw CancellationError() }
            MobileTaskCenter.shared.reportDetail(id, device)
            let modelIDs = try selectionIDs.get()
            let input = try await workspace.audio(source: source, trackID: track) { progress(0.12 * $0) }
            defer { withExtendedLifetime(input) {} }
            var timing: KoumoriPrediction?
            var alignment = ""
            if let timingSession {
                MobileTaskCenter.shared.reportDetail(id, "Koumori · " + timingDevice)
                do {
                    let prediction = try await workspace.alignedTiming(for: timingSession.get(), input: input) {
                        progress(0.12 + 0.38 * $0)
                    }
                    timing = prediction
                    alignment = ["Koumori " + timingDevice + " → " + (prediction.backend ?? "cpu"),
                                 prediction.fallbackReason].compactMap { $0 }.joined(separator: " · ")
                } catch is CancellationError {
                    throw CancellationError()
                } catch {
                    try Task.checkCancellation()
                    guard timingDevice == "auto" else { throw error }
                    alignment = "Koumori · " + error.localizedDescription
                }
            }
            let prefix = alignment.isEmpty ? "" : alignment + " · "
            let begin = align ? 0.50 : 0.12
            let output = try await MobileSpeech.analyze(mode: operation, pcm: input.file, language: language,
                start: selection?.lowerBound, end: selection?.upperBound, speakerId: speaker,
                intervals: fill ? intervals : nil, device: device, library: library,
                timing: timing?.segments, maximumSnapMilliseconds: snap, modelIDs: modelIDs, detail: { detail in
                    Task { @MainActor in MobileTaskCenter.shared.reportDetail(id, prefix + detail) }
                }, progress: { progress(begin + (1 - begin) * $0) })
            if Task.isCancelled {
                SpeechReview.removeExcerpts(output)
                throw CancellationError()
            }
            guard generation == workspace.generation, revision == session.previewRevision,
                  !session.hasSubtitleDrafts, self.taskID == id, input.matches(source: source, trackID: track) else {
                SpeechReview.removeExcerpts(output)
                throw EngineError(message: String(localized: "工程或音轨已变化，请重新分析。"))
            }
            if fill {
                try review.mergeText(output, into: rows)
            } else {
                let results = projectedRows(output, mode: review.mode, offset: offset)
                if review.mode == .speakers {
                    stopAudition()
                    let accepted = Set(results.map { $0.source.id })
                    SpeechReview.removeExcerpts(output.filter { !accepted.contains($0.id) })
                }
                review.load(results, generation: generation, revision: revision)
            }
            return nil
        }
    }
}
