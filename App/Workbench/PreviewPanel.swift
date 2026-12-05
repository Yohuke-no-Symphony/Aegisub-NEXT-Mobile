import AVFoundation
import SwiftUI

struct PreviewPanel: View {
    let session: WorkbenchSession
    var compact: Bool = false
    let showImport: (ImportAction) -> Void
    private let settings = MobileSettings.shared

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
            SubtitlePreview(media: session.media, cues: session.overlayCues(trackIDs: visible),
                            frameProvider: try? session.frameProvider(trackIDs: visible),
                            revision: session.previewRevision, imageProvider: try? session.imageProvider(trackIDs: visible),
                            standaloneSize: session.media.isAudioOnly || hasSceneContent ? projectSize : nil,
                            standaloneTime: session.projectTime + session.playbackOffset, visibleTrackIDs: visible)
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
            controls
                .background(WorkbenchTheme.inset)
        }
    }

    private var projectSize: CGSize {
        CGSize(width: max(1, session.snapshot?.width ?? 1920), height: max(1, session.snapshot?.height ?? 1080))
    }

    private var hasSceneContent: Bool {
        session.snapshot?.sceneTracks?.contains { !$0.clips.isEmpty } == true
    }

    private var displaySize: CGSize {
        guard let size = session.media.player.currentItem?.presentationSize, size.width > 0, size.height > 0 else { return projectSize }
        return size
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
            .mobileShortcut(.previousFrame)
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
            .mobileShortcut(.play)
            .contextMenu {
                if let cue = session.cue {
                    Button("试听当前字幕", systemImage: "waveform") {
                        let offset = session.playbackOffset
                        session.media.audition(from: cue.start.seconds + offset, to: cue.end.seconds + offset)
                    }
                    Button("试听入点前", systemImage: "backward") {
                        let endpoint = cue.start.seconds + session.playbackOffset
                        session.media.audition(from: max(0, endpoint - Double(settings.auditionMilliseconds) / 1000), to: endpoint)
                    }
                    Button("试听出点后", systemImage: "forward") {
                        let endpoint = cue.end.seconds + session.playbackOffset
                        session.media.audition(from: endpoint, to: endpoint + Double(settings.auditionMilliseconds) / 1000)
                    }
                }
            }
            Button {
                session.media.step(by: 1)
            } label: {
                Image(systemName: "forward.frame")
                    .frame(minWidth: 35, minHeight: 37)
            }
            .accessibilityLabel("下一帧")
            .mobileShortcut(.nextFrame)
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
