import SwiftUI

struct MediaRelinkPanel: View {
    let session: WorkbenchSession
    let request: MediaRelinkRequest

    @Environment(\.dismiss) private var dismiss
    @State private var video: Int?
    @State private var audio: Int?
    @State private var connecting = false
    @State private var error: String?

    init(session: WorkbenchSession, request: MediaRelinkRequest) {
        self.session = session
        self.request = request
        _video = State(initialValue: request.initialVideo)
        _audio = State(initialValue: request.initialAudio)
    }

    var body: some View {
        NavigationStack {
            Form {
                Text(request.url.lastPathComponent)
                if let issue = session.mediaIssue { Text(issue.message).foregroundStyle(.secondary) }
                streamPicker("视频流", isVideo: true, value: $video)
                streamPicker("音频流", isVideo: false, value: $audio)
                if connecting { ProgressView() }
                if let error { Text(error).foregroundStyle(.red) }
            }
            .navigationTitle("选择媒体流")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }.disabled(connecting)
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("连接") { connect() }
                        .disabled(connecting || (video == nil && audio == nil))
                        .accessibilityIdentifier("media.relink.confirm")
                }
            }
        }
        .interactiveDismissDisabled(connecting)
    }

    private func streamPicker(_ title: LocalizedStringKey, isVideo: Bool, value: Binding<Int?>) -> some View {
        Picker(title, selection: value) {
            Text("无").tag(Int?.none)
            ForEach(request.streams.filter { $0.isVideo == isVideo }) { stream in
                Text(stream.title).tag(Int?.some(stream.id))
            }
        }
    }

    private func connect() {
        connecting = true
        error = nil
        Task {
            defer { connecting = false }
            if await session.relinkMedia(request, videoIndex: video, audioIndex: audio) {
                dismiss()
            } else {
                error = session.errorMessage ?? String(localized: "无法连接所选媒体。")
                session.errorMessage = nil
            }
        }
    }
}
