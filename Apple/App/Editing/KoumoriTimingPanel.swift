import CoreMedia
import SwiftUI

struct KoumoriTimingInterval: Encodable {
    let start: MediaTimestamp
    let end: MediaTimestamp
    var id: UUID?
    var text: String?
    var speakerId: UUID?
    var speakerName: String?
    var speakerColor: String?
}

private struct KoumoriTimingRequest: Encodable {
    let kind = "applyKoumoriTiming"
    let projectId: String
    let name: String
    let intervals: [KoumoriTimingInterval]
}

extension WorkbenchSession {
    func applyKoumoriIntervals(_ intervals: [KoumoriTimingInterval], generation: UUID,
                              revision: UInt64, name: String = "Koumori") throws {
        guard let projectId = snapshot?.id, generation == media.koumori.generation,
              revision == previewRevision, !isSavingProject, !hasSubtitleDrafts else {
            throw EngineError(message: String(localized: "工程或音轨已变化，请重新分析。"))
        }
        let previous = Set(snapshot?.tracks.map(\.id) ?? [])
        guard performSceneRequest(KoumoriTimingRequest(projectId: projectId, name: name, intervals: intervals)) else {
            throw EngineError(message: errorMessage ?? String(localized: "无法应用打轴结果。"))
        }
        if let track = snapshot?.tracks.first(where: { !previous.contains($0.id) }), let cue = track.cues.first {
            select(cue: cue, track: track)
        }
    }
}

struct SpeechAnalysisPanel: View {
    let session: WorkbenchSession
    @State private var settings = false
    @State private var requestReplacement = false

    private var workspace: SpeechReviewWorkspace { session.media.koumori.speech }
    private var review: SpeechReview { workspace.current }

    private var job: MobileTask? {
        let speech = workspace.job
        if speech?.state.isActive == true { return speech }
        let timing = session.media.koumori.job
        if timing?.state.isActive == true ||
            (workspace.mode == .timing && (timing?.started ?? .distantPast) > (speech?.started ?? .distantPast)) {
            return timing
        }
        return speech
    }

    var body: some View {
        @Bindable var workspace = workspace
        VStack(spacing: 6) {
            HStack {
                Picker("语音分析", selection: $workspace.mode) {
                    ForEach(SpeechMode.allCases) { mode in Text(mode.title).tag(mode) }
                }
                .pickerStyle(.segmented)
                .accessibilityIdentifier("speechAnalysis.mode")
                WorkbenchToolbarButton("语音分析设置", icon: "gearshape") { settings = true }
                    .accessibilityIdentifier("speechAnalysis.settings")
            }
            .padding(.horizontal, 8)
            .padding(.top, 6)
            controls
            if let job, job.state.isActive {
                HStack {
                    ProgressView(value: job.progress)
                    Button("取消分析") { MobileTaskCenter.shared.cancel(job.id) }
                }
                .padding(.horizontal, 8)
            } else if let detail = job?.detail {
                Text(verbatim: detail).font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
            }
            if review.revision != nil && !review.isCurrent(session) {
                Text("工程或音轨已变化，请重新分析。").font(.footnote).foregroundStyle(WorkbenchTheme.warning)
            }
            if review.candidates.isEmpty {
                if job?.state.isActive != true {
                    Text(!session.media.hasAudio ? "请先打开带音轨的媒体。" :
                        (review.revision != nil ? "这条音轨没有可用的字幕区间。" : "分析完成后可逐条试听并修改字幕。"))
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            } else {
                results
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("workbench.speechAnalysis")
        .onAppear {
            do { workspace.roles = try session.listVoices().map(SpeechIdentity.init) }
            catch { session.show(error) }
        }
        .onDisappear { workspace.stopAudition() }
        .onChange(of: session.media.koumori.predictionID, initial: true) { workspace.loadTiming(session) }
        .onChange(of: workspace.mode) { workspace.stopAudition() }
        .confirmationDialog("重新分析会替换当前候选。", isPresented: $requestReplacement, titleVisibility: .visible) {
            Button("重新分析", role: .destructive) { workspace.analyze(session) }
        }
        .sheet(isPresented: $settings) {
            NavigationStack {
                SpeechSettingsView(settings: MobileSettings.shared)
                    .toolbar {
                        ToolbarItem(placement: .confirmationAction) {
                            Button("完成") { settings = false }
                        }
                    }
            }
        }
    }

    private var controls: some View {
        @Bindable var workspace = workspace
        @Bindable var review = review
        let busy = job?.state.isActive == true
        let disabled = !session.media.hasAudio || session.isSavingProject || session.hasSubtitleDrafts
        let ready = review.isCurrent(session) && !review.selected.isEmpty && !busy && !disabled
        let timingDisabled = workspace.mode == .timing && MobileSettings.shared.value("Koumori.Enabled")?.boolean == false
        return ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 12) {
                Button(review.candidates.isEmpty ? "分析所选音轨" : "重新分析", systemImage: "waveform") {
                    if review.candidates.isEmpty { workspace.analyze(session) } else { requestReplacement = true }
                }
                .disabled(busy || disabled || timingDisabled)
                .accessibilityIdentifier("speechAnalysis.analyze")
                if timingDisabled {
                    Button("启用 Koumori") { settings = true }
                }
                if workspace.mode != .timing {
                    Picker("分析范围", selection: $workspace.useSelection) {
                        Text("整轨").tag(false)
                        Text("播放选区").tag(true)
                    }
                    .pickerStyle(.menu)
                    .accessibilityIdentifier("speechAnalysis.range")
                }
                if workspace.mode == .speakers {
                    Picker("指定角色", selection: $workspace.target) {
                        Text("全部角色").tag(UUID?.none)
                        ForEach(workspace.roles) { role in Text(role.name).tag(Optional(role.id)) }
                    }
                    .pickerStyle(.menu)
                    .accessibilityIdentifier("speechAnalysis.target")
                }
                languageMenu
                if !review.candidates.isEmpty {
                    Button("采纳所选", systemImage: "text.badge.plus") {
                        do { try review.apply(session) } catch { session.show(error) }
                    }
                    .disabled(!ready)
                    .accessibilityIdentifier("speechAnalysis.apply")
                    if workspace.mode != .transcription {
                        Button("转写所选", systemImage: "text.quote") { workspace.analyze(session, fill: true) }
                            .disabled(!ready)
                            .accessibilityIdentifier("speechAnalysis.fill")
                    }
                    let available = review.filtered.filter { !$0.generated && ($0.speaker == nil || !$0.tooShort) }
                    let deselect = available.allSatisfy(\.included)
                    Button(deselect ? "取消全选" : "全选") {
                        for row in available { row.included = !deselect }
                    }
                    .disabled(available.isEmpty || busy)
                    if workspace.mode == .speakers {
                        Picker("角色筛选", selection: $review.filter) {
                            Text("全部角色").tag(UUID?.none)
                            ForEach(review.identities) { role in Text(role.name).tag(Optional(role.id)) }
                        }
                        .pickerStyle(.menu)
                        .accessibilityIdentifier("speechAnalysis.filter")
                        Button(workspace.showTimeline ? "在时间线隐藏" : "在时间线显示") {
                            workspace.showTimeline.toggle()
                        }
                        .accessibilityIdentifier("speechAnalysis.timeline")
                    }
                    Button("清除结果", role: .destructive) {
                        workspace.stopAudition()
                        review.clear()
                    }
                    .disabled(busy)
                    .accessibilityIdentifier("speechAnalysis.clear")
                }
            }
            .font(.subheadline)
            .buttonStyle(.borderless)
            .padding(.horizontal, 10)
        }
    }

    private var languageMenu: some View {
        @Bindable var workspace = workspace
        return Picker("转写语言", selection: $workspace.language) {
            Text("自动检测").tag("auto")
            ForEach(["zh", "ja", "en", "ko", "fr", "de", "es", "it", "pt", "ru", "ar", "hi", "th", "vi", "id", "yue"], id: \.self) { code in
                Text(MobileSettings.shared.locale.localizedString(forLanguageCode: code) ?? code).tag(code)
            }
        }
        .pickerStyle(.menu)
        .accessibilityIdentifier("speechAnalysis.language")
    }

    private var results: some View {
        let review = review
        let rows = review.filtered
        return ScrollViewReader { proxy in
            List(rows) { row in
                SpeechCandidateRow(session: session, review: review, row: row)
                    .disabled(!review.isCurrent(session) || job?.state.isActive == true)
                    .listRowBackground(review.focus == row.id ? WorkbenchTheme.accent.opacity(0.1) : Color.clear)
                    .id(row.id)
            }
            .listStyle(.plain)
            .scrollDismissesKeyboard(.interactively)
            .onChange(of: review.focus, initial: true) {
                if let id = review.focus { proxy.scrollTo(id, anchor: .center) }
            }
        }
    }
}

private struct SpeechCandidateRow: View {
    let session: WorkbenchSession
    let review: SpeechReview
    @Bindable var row: SpeechCandidate

    private var workspace: SpeechReviewWorkspace { session.media.koumori.speech }

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack(spacing: 10) {
                Button {
                    row.included.toggle()
                } label: {
                    Image(systemName: row.included ? "checkmark.square.fill" : "square")
                }
                .accessibilityLabel("采纳所选")
                .disabled(row.generated || (row.speaker != nil && row.tooShort))
                if let speaker = row.speaker {
                    Menu {
                        Button("确认当前发言") { row.assign(speaker, individual: true) }
                        if row.group != nil {
                            Button("确认整组") { review.assignGroup(of: row, to: speaker) }
                                .disabled(row.source.canReviewTogether != true)
                        }
                        if !workspace.roles.isEmpty {
                            Menu("指定角色") {
                                ForEach(workspace.roles) { role in
                                    Button(role.name) { row.assign(role, individual: true) }
                                }
                            }
                            if row.group != nil && row.source.canReviewTogether == true {
                                Menu("确认整组") {
                                    ForEach(workspace.roles) { role in
                                        Button(role.name) { review.assignGroup(of: row, to: role) }
                                    }
                                }
                            }
                        }
                    } label: {
                        Label(speaker.name, systemImage: row.reviewed ? "person.fill.checkmark" : "person.crop.circle.badge.questionmark")
                            .foregroundStyle(StyleColor.color(speaker.color))
                            .lineLimit(1)
                    }
                    .disabled(row.generated || row.tooShort)
                } else if row.source.score.isFinite {
                    Text(row.source.score, format: .percent.precision(.fractionLength(0))).foregroundStyle(.secondary)
                }
                if row.source.isOverlap == true { Text("重叠发言").foregroundStyle(WorkbenchTheme.warning) }
                Spacer(minLength: 0)
                if row.generated { Text("已生成").foregroundStyle(.secondary) }
                Button("定位", systemImage: "scope") {
                    if let interval = row.interval {
                        review.focus = row.id
                        session.seek(interval.start.seconds)
                        session.clipTrackState.timelineSeekGeneration &+= 1
                    }
                }
                .labelStyle(.iconOnly)
                .disabled(row.interval == nil)
                Button("试听", systemImage: "play.fill") {
                    if let interval = row.interval {
                        workspace.stopAudition()
                        session.media.audition(from: interval.start.seconds + session.playbackOffset,
                                               to: interval.end.seconds + session.playbackOffset)
                    }
                }
                .labelStyle(.iconOnly)
                .disabled(row.interval == nil)
                if let path = row.isolatedPath {
                    Button("试听分离人声", systemImage: "ear") { workspace.auditionIsolated(path, session: session) }
                        .labelStyle(.iconOnly)
                }
                if row.speaker != nil && row.source.isOverlap != true && !workspace.roles.isEmpty {
                    Menu {
                        ForEach(workspace.roles) { role in
                            Button(role.name) {
                                guard let interval = row.interval else { return }
                                session.registerVoiceTurn(roleID: role.id, startUs: Int64((interval.start.seconds * 1e6).rounded()),
                                                          endUs: Int64((interval.end.seconds * 1e6).rounded()))
                            }
                        }
                    } label: { Label("登记声样", systemImage: "waveform.badge.plus").labelStyle(.iconOnly) }
                }
            }
            .font(.subheadline)
            .buttonStyle(.borderless)
            if let message = row.reviewMessage {
                Text(verbatim: message)
                    .font(.caption).foregroundStyle(WorkbenchTheme.warning)
            }
            HStack {
                TextField("入点", text: $row.start)
                Image(systemName: "arrow.right").accessibilityHidden(true)
                TextField("出点", text: $row.end)
            }
            .font(.subheadline.monospacedDigit())
            .disabled(row.generated)
            TextField("字幕正文", text: $row.text, axis: .vertical)
                .disabled(row.generated)
                .accessibilityIdentifier("speechAnalysis.text.\(row.id)")
        }
        .textFieldStyle(.roundedBorder)
        .onChange(of: row.start) { updateInterval() }
        .onChange(of: row.end) { updateInterval() }
        .onChange(of: row.speaker) {
            if let filter = review.filter, !review.candidates.contains(where: { $0.speaker?.id == filter }) {
                review.filter = nil
            }
            review.rebuildTimeline()
        }
    }

    private func updateInterval() {
        if row.speaker != nil, row.interval != nil, row.tooShort { row.included = false }
        review.rebuildTimeline()
    }
}
