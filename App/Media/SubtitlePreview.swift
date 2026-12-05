import AVFoundation
import SwiftUI

struct SubtitlePreview: View {
    let session: WorkbenchSession
    let previewQuality: MobilePreviewQuality

    var body: some View {
        let media = session.media
        let hasVideo = media.sourceURL != nil && !media.isAudioOnly
        let hasScene = session.snapshot?.sceneTracks?.contains { !$0.clips.isEmpty } == true
        ZStack {
            Color.black
            if hasVideo || media.isAudioOnly || hasScene {
                let canvas = CGSize(width: session.snapshot?.width ?? 1920, height: session.snapshot?.height ?? 1080)
                let size = previewQuality.fittedSize(for: canvas)
                let tracks = session.visiblePreviewTrackIDs
                let player = hasVideo ? media.player : nil
                let configuration = PreviewOverlayConfiguration(session: ObjectIdentifier(session), revision: session.previewRevision,
                    tracks: tracks, accessURL: session.projectDirectoryAccessURL, size: size,
                    item: media.player.currentItem.map(ObjectIdentifier.init))
                PreviewSurface(player: player, canvas: canvas, configuration: configuration,
                               time: session.projectTime + session.playbackOffset, playing: media.isPlaying,
                               frameRate: media.frameRate) {
                    SubtitleFrameCompositor(provider: try? session.frameProvider(trackIDs: tracks),
                                            imageProvider: try? session.imageProvider(trackIDs: tracks, previewSize: size))
                }
                .accessibilityLabel(hasVideo ? "视频预览" : "工程画布预览")
            } else {
                ContentUnavailableView("暂无媒体", systemImage: "film")
                    .foregroundStyle(.secondary)
            }
        }
        .clipped()
    }
}

struct PreviewOverlayConfiguration: Equatable {
    let session: ObjectIdentifier
    let revision: UInt64
    let tracks: Set<String>?
    let accessURL: URL?
    let size: CGSize
    let item: ObjectIdentifier?
}

private struct PreviewSurface: UIViewRepresentable {
    let player: AVPlayer?
    let canvas: CGSize
    let configuration: PreviewOverlayConfiguration
    let time: Double
    let playing: Bool
    let frameRate: Double
    let makeRenderer: () -> SubtitleFrameCompositor

    func makeUIView(context: Context) -> PreviewSurfaceView { PreviewSurfaceView() }

    func updateUIView(_ view: PreviewSurfaceView, context: Context) {
        view.configure(player: player, canvas: canvas, configuration: configuration, makeRenderer: makeRenderer)
        view.request(time: time, playing: playing, frameRate: frameRate)
    }

    static func dismantleUIView(_ view: PreviewSurfaceView, coordinator: ()) {
        view.stop()
    }
}
