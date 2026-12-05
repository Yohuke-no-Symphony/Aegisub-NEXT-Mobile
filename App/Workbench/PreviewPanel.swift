import SwiftUI

struct PreviewPanel: View {
    let session: WorkbenchSession
    var compact: Bool = false

    var body: some View {
        VStack(spacing: 0) {
            if !compact {
                PanelHeader(title: "视频预览", icon: "rectangle.inset.filled") {
                    Text(SessionDuration.format(session.media.duration))
                        .foregroundStyle(.secondary)
                        .font(.caption.monospacedDigit())
                }
            }
            SubtitlePreview(media: session.media, cues: session.overlayCues, frameProvider: try? session.frameProvider(),
                            revision: session.previewRevision, imageProvider: try? session.imageProvider())
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(.black)
                .accessibilityIdentifier("workbench.preview")
            controls
                .background(WorkbenchTheme.inset)
        }
    }

    private var controls: some View {
        HStack(spacing: compact ? 9 : 16) {
            Text(MediaTimestamp(seconds: session.projectTime).display)
                .font(.system(.footnote, design: .monospaced).weight(.semibold))
                .foregroundStyle(WorkbenchTheme.accent)
                .accessibilityIdentifier("transport.time")
            Spacer(minLength: 0)
            Button {
                session.media.step(by: -1)
            } label: {
                Image(systemName: "backward.frame")
                    .frame(minWidth: 35, minHeight: 37)
            }
            .accessibilityLabel("上一帧")
            Button {
                session.media.togglePlay()
            } label: {
                Image(systemName: session.media.isPlaying ? "pause.fill" : "play.fill")
                    .foregroundStyle(WorkbenchTheme.accent)
                    .frame(width: 39, height: 32)
                    .background(WorkbenchTheme.accent.opacity(0.14), in: .rect(cornerRadius: 6))
            }
            .accessibilityLabel(session.media.isPlaying ? "暂停" : "播放")
            .accessibilityIdentifier("transport.play")
            Button {
                session.media.step(by: 1)
            } label: {
                Image(systemName: "forward.frame")
                    .frame(minWidth: 35, minHeight: 37)
            }
            .accessibilityLabel("下一帧")
            Spacer(minLength: 0)
            if session.media.frameRate > 0 {
                Text("\(session.media.frameRate, specifier: "%g") fps")
                    .font(.caption.monospacedDigit())
                    .foregroundStyle(.secondary)
            }
        }
        .buttonStyle(.plain)
        .padding(.horizontal, 10)
        .frame(minHeight: 43)
    }
}
