import SwiftUI
import UniformTypeIdentifiers

struct ExportPanel: View {
    @Environment(\.dismiss) private var dismiss
    let session: WorkbenchSession
    var initialMode = ExportMode.subtitles

    @State private var mode = ExportMode.subtitles
    @State private var trackID: String?
    @State private var burnedTracks: Set<String> = []
    @State private var height: Int?
    @State private var quality = BurnInQuality.balanced
    @State private var videoPreset: UUID?
    @State private var jobID: UUID?
    @State private var subtitleOutput: WorkbenchDocument?
    @State private var savingSubtitle = false
    @State private var subtitleFormat = SubtitleExportFormat.ass
    @State private var subtitleReview: SubtitleExportReview?
    @State private var subtitleTask: Task<Void, Never>?
    @State private var errorMessage: String?
    private let settings = MobileSettings.shared
    private let center = MobileTaskCenter.shared

    private var tracks: [(id: String, name: String)] {
        if let sceneTracks = session.snapshot?.sceneTracks, !sceneTracks.isEmpty {
            return sceneTracks.map { ($0.id, $0.name) }
        }
        return session.snapshot?.tracks.map { ($0.id, $0.name) } ?? []
    }

    private var job: MobileTask? {
        let resource = session.exportResource
        let jobs = center.entries.filter {
            $0.kind == .videoExport && ($0.resource == resource || $0.resource == session.recoveryURL.path)
        }
        return jobs.first(where: { $0.state.isActive }) ?? jobs.first(where: { $0.id == jobID }) ?? jobs.first
    }

    var body: some View {
        NavigationStack {
            Form {
                Picker("导出类型", selection: $mode) {
                    ForEach(ExportMode.allCases) { Text($0.title).tag($0) }
                }
                .pickerStyle(.segmented)
                if mode == .video { videoSettings }
                else { subtitleSettings }
                if let errorMessage {
                    Text(errorMessage).foregroundStyle(WorkbenchTheme.warning).accessibilityIdentifier("export.error")
                }
            }
            .navigationTitle("导出")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("关闭") { dismiss() } } }
        }
        .accessibilityIdentifier("export.sheet")
        .tint(WorkbenchTheme.accent)
        .onAppear {
            mode = initialMode
            burnedTracks = session.defaultExportTrackIDs
        }
        .onChange(of: session.exportResource) { _, _ in
            burnedTracks = session.defaultExportTrackIDs
            jobID = nil
            clearSubtitleReview()
        }
        .onChange(of: subtitleFormat) { clearSubtitleReview() }
        .onChange(of: trackID) { clearSubtitleReview() }
        .onChange(of: mode) { clearSubtitleReview() }
        .onChange(of: session.previewRevision) { subtitleReview = nil }
        .onDisappear { subtitleTask?.cancel() }
        .fileExporter(isPresented: $savingSubtitle, document: subtitleOutput,
                      contentType: subtitleFormat.contentType,
                      defaultFilename: session.title) { result in
            if case .failure(let error) = result { errorMessage = error.localizedDescription }
            subtitleOutput = nil
        }
    }

    @ViewBuilder private var subtitleSettings: some View {
        Section("字幕文件") {
            Picker("格式", selection: $subtitleFormat) {
                ForEach(SubtitleExportFormat.allCases, id: \.self) { format in
                    Text(verbatim: format.title).tag(format)
                }
            }
            Picker("轨道", selection: $trackID) {
                Text("全部轨道").tag(String?.none)
                ForEach(session.snapshot?.tracks ?? []) { track in Text(track.name).tag(Optional(track.id)) }
            }
            if subtitleTask != nil {
                ProgressView("正在转换字幕")
            } else if subtitleReview == nil {
                Button("导出字幕文件", systemImage: "square.and.arrow.up", action: exportSubtitles)
                    .disabled(session.snapshot?.tracks.isEmpty != false)
            }
        }
        if let subtitleReview {
            Section("转换诊断") {
                ForEach(Array(subtitleReview.diagnostics.enumerated()), id: \.offset) { _, diagnostic in
                    Label(diagnostic.message, systemImage: "exclamationmark.triangle")
                }
                Button("继续导出") { saveSubtitle(subtitleReview) }
                    .accessibilityIdentifier("subtitle-export.confirm")
                Button("取消", role: .cancel) { clearSubtitleReview() }
            }
        }
    }

    private var videoSettings: some View {
        Group {
            Section("媒体") {
                LabeledContent("源文件", value: session.media.sourceURL?.lastPathComponent ?? "未连接")
                LabeledContent("容器", value: "MP4")
                LabeledContent("编码", value: "H.264／AAC · SDR")
            }
            Section("输出") {
                if !settings.videoPresets.isEmpty {
                    Picker("压制预设", selection: $videoPreset) {
                        Text("自定义").tag(UUID?.none)
                        ForEach(settings.videoPresets) { Text($0.name).tag(Optional($0.id)) }
                    }
                    .onChange(of: videoPreset) { _, selected in
                        if let preset = settings.videoPresets.first(where: { $0.id == selected }) {
                            height = preset.height
                            quality = preset.quality
                        }
                    }
                }
                Picker("分辨率", selection: $height) {
                    Text("跟随素材").tag(Int?.none)
                    ForEach([1080, 720, 480], id: \.self) { Text("\($0)p").tag(Optional($0)) }
                }
                Picker("质量", selection: $quality) {
                    Text("小文件").tag(BurnInQuality.small)
                    Text("均衡").tag(BurnInQuality.balanced)
                    Text("高质量").tag(BurnInQuality.high)
                }
            }
            Section("烧录轨道") {
                ForEach(tracks, id: \.id) { track in
                    Toggle(track.name, isOn: Binding(
                        get: { burnedTracks.contains(track.id) },
                        set: { if $0 { burnedTracks.insert(track.id) } else { burnedTracks.remove(track.id) } }
                    ))
                }
            }
            Section {
                if let job, job.state.isActive {
                    if job.state == .preparing {
                        ProgressView("正在准备压制")
                    } else {
                        ProgressView(value: job.progress).accessibilityLabel("压制进度")
                    }
                    if let detail = job.detail { Text(detail).font(.footnote).foregroundStyle(.secondary) }
                    Button("取消压制", role: .destructive) { center.cancel(job.id) }
                        .disabled(job.state == .cancelling)
                } else {
                    if let job, let output = center.output(for: job.id) {
                        ShareLink(item: output) { Label("存储或分享影片", systemImage: "square.and.arrow.up") }
                    }
                    if let job, let detail = job.detail { Text(detail).foregroundStyle(WorkbenchTheme.warning) }
                    if let job, center.canAuthorize(job.id) {
                        Text("可在任务中心重新选择原素材。").font(.footnote).foregroundStyle(.secondary)
                    }
                    Button("开始压制", systemImage: "film.stack", action: startExport)
                        .accessibilityIdentifier("export.video.start")
                        .disabled(session.media.sourceURL == nil || session.media.isAudioOnly)
                }
            }
        }
    }

    private func exportSubtitles() {
        clearSubtitleReview()
        errorMessage = nil
        subtitleTask = Task {
            defer { if !Task.isCancelled { subtitleTask = nil } }
            do {
                let review = try await session.prepareSubtitleExport(trackID: trackID, format: subtitleFormat)
                try Task.checkCancellation()
                if review.diagnostics.isEmpty { saveSubtitle(review) }
                else { subtitleReview = review }
            } catch is CancellationError {
            } catch { if !Task.isCancelled { errorMessage = error.localizedDescription } }
        }
    }

    private func clearSubtitleReview() {
        subtitleTask?.cancel()
        subtitleTask = nil
        subtitleReview = nil
    }

    private func saveSubtitle(_ review: SubtitleExportReview) {
        subtitleOutput = WorkbenchDocument(bytes: Data(review.text.utf8))
        subtitleReview = nil
        savingSubtitle = true
    }

    private func startExport() {
        errorMessage = nil
        do {
            var options = settings.videoPresets.first { $0.id == videoPreset }?.options ?? BurnInOptions()
            if quality != options.quality { options.videoBitrate = nil }
            options.height = height
            options.quality = quality
            let submission = try session.makeVideoExport(trackIDs: burnedTracks.intersection(tracks.map(\.id)), options: options)
            jobID = center.submitVideo(submission)
        } catch { errorMessage = error.localizedDescription }
    }
}
