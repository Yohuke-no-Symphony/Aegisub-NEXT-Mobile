import AVFoundation
import SwiftUI

struct PreviewPanel: View {
    @Bindable var settings = MobileSettings.shared
    let session: WorkbenchSession
    var compact: Bool = false
    let showImport: (ImportAction) -> Void

    var body: some View {
        VStack(spacing: 0) {
            if !compact {
                PanelHeader(title: "视频预览", icon: "rectangle.inset.filled") {
                    Text(SessionDuration.format(session.media.duration))
                        .foregroundStyle(.secondary)
                        .font(.caption.monospacedDigit())
                }
            }
            let visible = session.visiblePreviewTrackIDs
            SubtitlePreview(session: session, previewQuality: settings.previewQuality)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(.black)
                .overlay {
                    if let selected = session.selectedSceneClip, visible?.contains(selected.trackId) == false {
                        EmptyView()
                    } else {
                        SceneCanvasOverlay(session: session, projectSize: projectSize, displaySize: displaySize)
                    }
                }
                .overlay(alignment: .bottom) {
                    if let issue = session.mediaIssue {
                        VStack(alignment: .leading, spacing: 4) {
                            Text(issue.message)
                                .font(.caption)
                                .lineLimit(2)
                            switch issue {
                            case .projectFolder:
                                Button("授权工程文件夹", systemImage: "folder.badge.person.crop") { showImport(.projectDirectory) }
                            case .relink:
                                Button("重新连接媒体", systemImage: "link") { showImport(.media) }
                            }
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(8)
                        .background(.regularMaterial)
                    }
                }
                .accessibilityIdentifier("workbench.preview")
                .parityBounds("parity.preview")
            controls
                .background(WorkbenchTheme.inset)
        }
    }

    private var projectSize: CGSize {
        CGSize(width: max(1, session.snapshot?.width ?? 1920), height: max(1, session.snapshot?.height ?? 1080))
    }

    private var displaySize: CGSize {
        guard let size = session.media.player.currentItem?.presentationSize, size.width > 0, size.height > 0 else { return projectSize }
        return size
    }

    private var controls: some View {
        HStack(spacing: compact ? 9 : 16) {
            PreviewTimeLabel(session: session)
            Spacer(minLength: 0)
            Button {
                session.stepPlayback(by: -1)
            } label: {
                Image(systemName: "backward.frame")
                    .frame(minWidth: 35, minHeight: 37)
            }
            .accessibilityLabel("上一帧")
            Button {
                session.togglePlayback()
            } label: {
                Image(systemName: session.media.isPlaying ? "pause.fill" : "play.fill")
                    .foregroundStyle(WorkbenchTheme.accent)
                    .frame(width: 39, height: 32)
                    .background(WorkbenchTheme.accent.opacity(0.14), in: .rect(cornerRadius: 6))
            }
            .accessibilityLabel(session.media.isPlaying ? "暂停" : "播放")
            .accessibilityIdentifier("transport.play")
            .contextMenu {
                if session.canAuditionSubtitle {
                    auditionButton(.auditionSubtitle, symbol: "waveform")
                    auditionButton(.auditionBeforeSubtitle, symbol: "backward")
                    auditionButton(.auditionAfterSubtitle, symbol: "forward")
                    auditionButton(.auditionSubtitleBegin, symbol: "play.fill")
                    auditionButton(.auditionSubtitleEnd, symbol: "play.end.fill")
                }
            }
            Button {
                session.stepPlayback(by: 1)
            } label: {
                Image(systemName: "forward.frame")
                    .frame(minWidth: 35, minHeight: 37)
            }
            .accessibilityLabel("下一帧")
            WorkbenchToolbarButton("循环播放", icon: "repeat", selected: session.loopPlayback) {
                session.setLoopPlayback(!session.loopPlayback)
            }
            .accessibilityIdentifier("transport.loop")
            Spacer(minLength: 0)
            Menu {
                Picker("预览质量", selection: $settings.previewQuality) {
                    ForEach(MobilePreviewQuality.allCases, id: \.self) { quality in
                        Text(quality.title).tag(quality)
                    }
                }
            } label: {
                VStack(spacing: 1) {
                    HStack(spacing: 3) {
                        Text(verbatim: "\(Int(settings.previewQuality.maximumSize.height))p")
                        Image(systemName: "chevron.down").font(.caption2)
                    }
                    if session.media.frameRate > 0 {
                        Text("\(session.media.frameRate, specifier: "%g") fps")
                            .font(.caption2.monospacedDigit())
                            .foregroundStyle(.secondary)
                    }
                }
                .font(.caption.monospacedDigit())
                .fixedSize()
                .frame(minWidth: 44, minHeight: 43)
            }
            .accessibilityLabel("预览质量")
            .accessibilityValue(Text(settings.previewQuality.title))
            .accessibilityIdentifier("preview.quality")
        }
        .buttonStyle(.plain)
        .padding(.horizontal, 10)
        .frame(minHeight: 43)
    }

    private func auditionButton(_ command: MobileShortcut, symbol: String) -> some View {
        Button(command.title, systemImage: symbol) { session.auditionSubtitle(command) }
    }
}

private struct PreviewTimeLabel: View {
    let session: WorkbenchSession

    var body: some View {
        Text(MediaTimestamp(seconds: session.projectTime).display)
            .font(.system(.footnote, design: .monospaced).weight(.semibold))
            .foregroundStyle(WorkbenchTheme.accent)
            .accessibilityIdentifier("transport.time")
    }
}
