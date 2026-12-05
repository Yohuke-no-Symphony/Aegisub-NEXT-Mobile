import CoreMedia
import SwiftUI

struct KoumoriTimingInterval: Encodable {
    let start: MediaTimestamp
    let end: MediaTimestamp
}

private struct KoumoriTimingRequest: Encodable {
    let kind = "applyKoumoriTiming"
    let projectId: String
    let name = "Koumori"
    let intervals: [KoumoriTimingInterval]
}

extension WorkbenchSession {
    func applyKoumoriIntervals(_ intervals: [KoumoriTimingInterval], generation: UUID,
                              revision: UInt64) throws {
        guard let projectId = snapshot?.id, generation == media.koumori.generation,
              revision == previewRevision, !isSavingProject, !hasSubtitleDrafts else {
            throw EngineError(message: "工程或音轨已变化，请重新打开打轴预览。")
        }
        let previous = Set(snapshot?.tracks.map(\.id) ?? [])
        guard performSceneRequest(KoumoriTimingRequest(projectId: projectId, intervals: intervals)) else {
            throw EngineError(message: errorMessage ?? "无法应用打轴结果。")
        }
        if let track = snapshot?.tracks.first(where: { !previous.contains($0.id) }), let cue = track.cues.first {
            select(cue: cue, track: track)
        }
    }
}

private struct TimingCandidate: Identifiable {
    let id: Int
    let startTime: MediaTimestamp
    let endTime: MediaTimestamp
    let confidence: Double
    var included = true
    var start: String
    var end: String

    init?(id: Int, segment: KoumoriPrediction.Segment, rate: Int, offset: MediaTimestamp?) {
        func projectTime(_ sample: Int64) -> MediaTimestamp {
            let shift = offset.map { time in
                if let scale = CMTimeScale(exactly: time.denominator), scale > 0 {
                    return CMTime(value: time.numerator, timescale: scale)
                }
                return CMTime(seconds: time.seconds, preferredTimescale: 1_000_000_000)
            } ?? .zero
            let result = CMTimeSubtract(CMTime(value: sample, timescale: CMTimeScale(rate)), shift)
            return MediaTimestamp(numerator: max(0, result.value), denominator: Int64(result.timescale))
        }
        startTime = projectTime(segment.startSample)
        endTime = projectTime(segment.endSample)
        guard endTime.seconds > startTime.seconds else { return nil }
        self.id = id
        confidence = segment.score
        start = startTime.display
        end = endTime.display
    }

    var interval: KoumoriTimingInterval? {
        guard let a = start == startTime.display ? startTime : MediaTimestamp.parse(start),
              let b = end == endTime.display ? endTime : MediaTimestamp.parse(end),
              a.seconds >= 0, b.seconds > a.seconds else { return nil }
        return .init(start: a, end: b)
    }
}

struct KoumoriTimingPanel: View {
    @Environment(\.dismiss) private var dismiss
    let session: WorkbenchSession
    @State private var rows: [TimingCandidate] = []
    @State private var generation: UUID?
    @State private var revision: UInt64 = 0
    @State private var error: String?

    private var workspace: KoumoriWorkspace { session.media.koumori }

    var body: some View {
        NavigationStack {
            List {
                if let job = workspace.job, job.state.isActive {
                    ProgressView(value: job.progress) { Text("正在分析所选音轨") }
                    Button("取消分析") { MobileTaskCenter.shared.cancel(job.id) }
                } else if workspace.prediction == nil {
                    if let detail = workspace.job?.detail { Text(detail).foregroundStyle(.secondary) }
                    Button("分析所选音轨", systemImage: "waveform", action: session.media.analyzeTiming)
                        .disabled(!session.media.hasAudio)
                } else if rows.isEmpty {
                    Text("这条音轨没有可用的字幕区间。")
                } else {
                    Button(rows.allSatisfy(\.included) ? "取消全选" : "全选") {
                        let next = !rows.allSatisfy(\.included)
                        for index in rows.indices { rows[index].included = next }
                    }
                    ForEach($rows) { $row in
                        VStack(alignment: .leading) {
                            HStack {
                                Toggle(isOn: $row.included) {
                                    Text("候选 \(row.id + 1) · \(row.confidence.formatted(.percent.precision(.fractionLength(0))))")
                                }
                                .toggleStyle(.button)
                                Spacer()
                                Button("试听", systemImage: "play.fill") {
                                    if let interval = row.interval {
                                        session.media.audition(from: interval.start.seconds + session.playbackOffset,
                                                               to: interval.end.seconds + session.playbackOffset)
                                    }
                                }
                                .buttonStyle(.borderless)
                                .disabled(row.interval == nil)
                            }
                            HStack {
                                TextField("入点", text: $row.start)
                                Image(systemName: "arrow.right").accessibilityHidden(true)
                                TextField("出点", text: $row.end)
                            }
                            .textFieldStyle(.roundedBorder)
                            .font(.body.monospacedDigit())
                        }
                    }
                }
                if let error { Text(error).foregroundStyle(WorkbenchTheme.warning) }
            }
            .navigationTitle("Koumori 自动打轴")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("关闭") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("采纳所选", action: apply).disabled(!rows.contains(where: \.included))
                        .accessibilityIdentifier("koumori.apply")
                }
            }
        }
        .onChange(of: workspace.prediction?.modelId, initial: true) {
            guard let prediction = workspace.prediction else { rows = []; return }
            generation = workspace.generation
            revision = session.previewRevision
            rows = prediction.segments.enumerated().compactMap {
                TimingCandidate(id: $0.offset, segment: $0.element, rate: prediction.sampleRate,
                                offset: session.snapshot?.media?.playbackOrigin)
            }
        }
        .onChange(of: workspace.generation) { dismiss() }
        .accessibilityIdentifier("koumori.review")
    }

    private func apply() {
        do {
            let selection = rows.filter(\.included)
            let intervals = selection.compactMap(\.interval)
            guard let generation, !intervals.isEmpty, intervals.count == selection.count,
                  intervals.allSatisfy({ $0.end.seconds <= session.media.duration - session.playbackOffset + 0.000_063 }) else {
                throw EngineError(message: "请检查所选字幕的入点和出点。")
            }
            try session.applyKoumoriIntervals(intervals, generation: generation, revision: revision)
            dismiss()
        } catch { self.error = error.localizedDescription }
    }
}
