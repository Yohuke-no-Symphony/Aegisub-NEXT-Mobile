import SwiftUI
import UniformTypeIdentifiers

struct ExportPanel: View {
    @Environment(\.dismiss) private var dismiss
    let session: WorkbenchSession

    @State private var mode = ExportMode.subtitles
    @State private var trackID: String?
    @State private var burnedTracks: Set<String> = []
    @State private var height: Int?
    @State private var quality = BurnInQuality.balanced
    @State private var output: URL?
    @State private var folder: URL?
    @State private var exportTask: Task<Void, Never>?
    @State private var subtitleOutput: WorkbenchDocument?
    @State private var savingSubtitle = false
    @State private var errorMessage: String?

    var body: some View {
        NavigationStack {
            Form {
                Picker("导出类型", selection: $mode) {
                    ForEach(ExportMode.allCases) { entry in
                        Text(entry.title).tag(entry)
                    }
                }
                .pickerStyle(.segmented)
                if mode == .video {
                    videoSettings
                } else {
                    subtitleSettings
                }
                if let errorMessage {
                    Section {
                        Text(errorMessage)
                            .foregroundStyle(WorkbenchTheme.warning)
                            .accessibilityIdentifier("export.error")
                    }
                }
            }
            .navigationTitle("导出")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("关闭") { dismiss() }
                        .disabled(exportTask != nil)
                }
            }
            .interactiveDismissDisabled(exportTask != nil)
        }
        .accessibilityIdentifier("export.sheet")
        .tint(WorkbenchTheme.accent)
        .task {
            burnedTracks = Set(session.snapshot?.tracks.map(\.id) ?? [])
        }
        .fileExporter(isPresented: $savingSubtitle, document: subtitleOutput,
                      contentType: WorkbenchDocument.assType, defaultFilename: session.title) { result in
            if case .failure(let error) = result {
                errorMessage = error.localizedDescription
            }
            subtitleOutput = nil
        }
        .onDisappear {
            exportTask?.cancel()
            if let folder {
                try? FileManager.default.removeItem(at: folder)
            }
        }
    }

    private var subtitleSettings: some View {
        Section("字幕文件") {
            LabeledContent("格式", value: "ASS")
            Picker("轨道", selection: $trackID) {
                Text("全部轨道").tag(String?.none)
                ForEach(session.snapshot?.tracks ?? []) { track in
                    Text(track.name).tag(Optional(track.id))
                }
            }
            Button("导出 ASS", systemImage: "square.and.arrow.up") { exportSubtitles() }
                .disabled(session.snapshot?.tracks.isEmpty != false)
        }
    }

    @ViewBuilder
    private var videoSettings: some View {
        Section("媒体") {
            LabeledContent("源文件", value: session.media.sourceURL?.lastPathComponent ?? "未连接")
            LabeledContent("容器", value: "MP4")
            LabeledContent("编码", value: "H.264／AAC · SDR")
        }
        Section("输出") {
            Picker("分辨率", selection: $height) {
                Text("跟随素材").tag(Int?.none)
                Text("1080p").tag(Optional(1080))
                Text("720p").tag(Optional(720))
                Text("480p").tag(Optional(480))
            }
            Picker("质量", selection: $quality) {
                Text("小文件").tag(BurnInQuality.small)
                Text("均衡").tag(BurnInQuality.balanced)
                Text("高质量").tag(BurnInQuality.high)
            }
        }
        Section("烧录轨道") {
            ForEach(session.snapshot?.tracks ?? []) { track in
                Toggle(track.name, isOn: Binding(
                    get: { burnedTracks.contains(track.id) },
                    set: { if $0 { burnedTracks.insert(track.id) } else { burnedTracks.remove(track.id) } }
                ))
            }
        }
        Section {
            if exportTask != nil {
                ProgressView(value: session.media.exportProgress ?? 0)
                    .accessibilityLabel("压制进度")
                Button("取消压制", role: .cancel) {
                    exportTask?.cancel()
                    session.media.cancelExport()
                }
            } else if let output {
                ShareLink(item: output) {
                    Label("存储或分享影片", systemImage: "square.and.arrow.up")
                }
                Button("重新压制", action: startExport)
            } else {
                Button("开始压制", systemImage: "film.stack", action: startExport)
                    .disabled(session.media.sourceURL == nil || session.media.isAudioOnly)
            }
        }
        .disabled(exportTask == nil && session.media.isAudioOnly)
    }

    private func exportSubtitles() {
        do {
            let track = session.snapshot?.tracks.first { $0.id == trackID }
            subtitleOutput = WorkbenchDocument(bytes: try session.bytesForASS(track: track))
            savingSubtitle = true
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    private func startExport() {
        if let folder { try? FileManager.default.removeItem(at: folder) }
        folder = nil
        output = nil
        errorMessage = nil
        let work = URL.temporaryDirectory.appending(path: "AegiNextBurn-\(UUID().uuidString)", directoryHint: .isDirectory)
        let safeTitle = session.title.replacingOccurrences(of: "/", with: "／").replacingOccurrences(of: ":", with: "：")
        let target = work.appending(path: safeTitle + ".mp4")
        do {
            try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
            let cues = session.overlayCues(trackIDs: burnedTracks)
            let provider = try session.frameProvider(trackIDs: burnedTracks, frozen: true)
            let image = try session.imageProvider(trackIDs: burnedTracks, frozen: true)
            let options = BurnInOptions(height: height, quality: quality)
            folder = work
            exportTask = Task { @MainActor in
                defer { exportTask = nil }
                do {
                    try await session.media.export(to: target, cues: cues, options: options, frameProvider: provider,
                                                   imageProvider: image)
                    output = target
                } catch is CancellationError {
                    try? FileManager.default.removeItem(at: work)
                    folder = nil
                } catch {
                    try? FileManager.default.removeItem(at: work)
                    folder = nil
                    errorMessage = error.localizedDescription
                }
            }
        } catch {
            try? FileManager.default.removeItem(at: work)
            errorMessage = error.localizedDescription
        }
    }
}
