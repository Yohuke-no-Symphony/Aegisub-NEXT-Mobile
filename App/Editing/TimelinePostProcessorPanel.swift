import SwiftUI

struct TimelinePostProcessorPanel: View {
    let session: WorkbenchSession

    @Environment(\.dismiss) private var dismiss
    @State private var configuration = MobileSettings.shared.timingPostProcessor
    @State private var scope: Scope = .project
    @State private var task: Task<Void, Never>?
    @State private var error: String?

    private var canReadVideo: Bool {
        session.media.sourceURL != nil && !session.media.isAudioOnly
    }

    var body: some View {
        NavigationStack {
            Form {
                Section("处理范围") {
                    Picker("处理范围", selection: $scope) {
                        Text("整个工程").tag(Scope.project)
                        if session.cue?.styleName != nil {
                            Text("当前样式").tag(Scope.style)
                        }
                        if session.cue != nil {
                            Text("当前字幕").tag(Scope.subtitle)
                        }
                    }
                }
                Section("起止时间") {
                    Toggle("提前入点", isOn: $configuration.leadInEnabled)
                    if configuration.leadInEnabled {
                        duration("提前时间", value: $configuration.leadInMilliseconds)
                    }
                    Toggle("延后出点", isOn: $configuration.leadOutEnabled)
                    if configuration.leadOutEnabled {
                        duration("延后时间", value: $configuration.leadOutMilliseconds)
                    }
                }
                Section("相邻字幕") {
                    Toggle("调整相邻字幕", isOn: $configuration.adjacencyEnabled)
                    if configuration.adjacencyEnabled {
                        duration("最大间隔", value: $configuration.maximumGapMilliseconds)
                        duration("最大重叠", value: $configuration.maximumOverlapMilliseconds)
                        Stepper("前条偏置 · \(configuration.biasPercent)%", value: $configuration.biasPercent, in: 0...100)
                    }
                }
                if canReadVideo {
                    Section("视频关键帧") {
                        Toggle("吸附到视频关键帧", isOn: $configuration.keyframeSnapEnabled)
                        if configuration.keyframeSnapEnabled {
                            duration("入点前", value: $configuration.startBeforeMilliseconds)
                            duration("入点后", value: $configuration.startAfterMilliseconds)
                            duration("出点前", value: $configuration.endBeforeMilliseconds)
                            duration("出点后", value: $configuration.endAfterMilliseconds)
                        }
                    }
                }
                if let error {
                    Text(error).foregroundStyle(.red)
                }
                if task != nil {
                    ProgressView("正在读取视频关键帧")
                }
            }
            .navigationTitle("事件后续处理器")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") {
                        task?.cancel()
                        dismiss()
                    }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("执行", action: apply)
                        .disabled(task != nil || !hasActiveStage)
                }
            }
            .onDisappear { task?.cancel() }
        }
    }

    private var hasActiveStage: Bool {
        configuration.leadInEnabled || configuration.leadOutEnabled || configuration.adjacencyEnabled ||
            (canReadVideo && configuration.keyframeSnapEnabled)
    }

    private func duration(_ title: String, value: Binding<Int>) -> some View {
        LabeledContent(title) {
            TextField(title, value: value, format: .number.grouping(.never))
                .keyboardType(.numberPad)
                .multilineTextAlignment(.trailing)
                .frame(idealWidth: 70, maxWidth: 100)
            Text("ms").foregroundStyle(.secondary)
        }
    }

    private func apply() {
        error = nil
        let indexSource = canReadVideo && configuration.keyframeSnapEnabled ? session.media.sourceURL : nil
        var command = EngineCommand(kind: "applyTimingPostProcessor")
        command.id = scope == .subtitle ? session.cue?.id : nil
        command.name = scope == .style ? session.cue?.styleName : nil
        command.parameters = [
            "leadInEnabled": .boolean(configuration.leadInEnabled),
            "leadInMilliseconds": .number(Double(configuration.leadInMilliseconds)),
            "leadOutEnabled": .boolean(configuration.leadOutEnabled),
            "leadOutMilliseconds": .number(Double(configuration.leadOutMilliseconds)),
            "adjacencyEnabled": .boolean(configuration.adjacencyEnabled),
            "maximumGapMilliseconds": .number(Double(configuration.maximumGapMilliseconds)),
            "maximumOverlapMilliseconds": .number(Double(configuration.maximumOverlapMilliseconds)),
            "biasPercent": .number(Double(configuration.biasPercent)),
            "keyframeSnapEnabled": .boolean(indexSource != nil),
            "startBeforeMilliseconds": .number(Double(configuration.startBeforeMilliseconds)),
            "startAfterMilliseconds": .number(Double(configuration.startAfterMilliseconds)),
            "endBeforeMilliseconds": .number(Double(configuration.endBeforeMilliseconds)),
            "endAfterMilliseconds": .number(Double(configuration.endAfterMilliseconds)),
        ]
        guard let indexSource else {
            perform(command)
            return
        }
        let origin = session.snapshot?.media?.playbackOrigin
        let trackID = session.media.selectedVideoTrackID
        task = Task {
            defer { task = nil }
            do {
                let index = try await TimelineVideoTimingIndex.read(indexSource, trackID: trackID, origin: origin)
                try Task.checkCancellation()
                command.source = String(decoding: try JSONEncoder().encode(index), as: UTF8.self)
                perform(command)
            } catch is CancellationError {
            } catch {
                self.error = error.localizedDescription
            }
        }
    }

    private func perform(_ command: EngineCommand) {
        if session.perform(command) {
            dismiss()
        } else if let message = session.errorMessage {
            error = message
            session.errorMessage = nil
        }
    }

    private enum Scope: Hashable {
        case project, style, subtitle
    }
}
