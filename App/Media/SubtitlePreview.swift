import AVFoundation
import SwiftUI

struct SubtitlePreview: View {
    let media: MediaSession
    let cues: [SubtitleOverlayCue]
    var frameProvider: SubtitleFrameProvider? = nil
    var revision: UInt64 = 0
    var imageProvider: SubtitleImageProvider? = nil

    var body: some View {
        ZStack {
            Color.black
            if media.sourceURL != nil, !media.isAudioOnly {
                PlayerSurface(player: media.player)
                    .accessibilityHidden(true)
            } else if media.isAudioOnly {
                audioCanvas
            } else {
                ContentUnavailableView("暂无媒体", systemImage: "film")
                    .foregroundStyle(.secondary)
            }
        }
        .clipped()
        .onAppear(perform: refreshPreview)
        .onChange(of: cues) { _, _ in refreshPreview() }
        .onChange(of: revision) { _, _ in refreshPreview() }
        .onChange(of: media.sourceURL) { _, _ in refreshPreview() }
    }

    private var audioCanvas: some View {
        Canvas { context, size in
            let width = min(size.width, size.height * 16 / 9)
            guard width > 0 else { return }
            let canvas = CGSize(width: 640, height: 360)
            let renderer = SubtitleFrameCompositor(cues: cues, provider: frameProvider, imageProvider: imageProvider)
            if let image = renderer.makeOverlay(time: media.timeSeconds, size: canvas) {
                let height = width * 9 / 16
                context.draw(Image(decorative: image, scale: 1),
                             in: CGRect(x: (size.width - width) / 2, y: (size.height - height) / 2,
                                        width: width, height: height))
            }
        }
        .accessibilityLabel("纯音频字幕预览")
    }

    private func refreshPreview() {
        media.updateSubtitles(cues, provider: frameProvider, imageProvider: imageProvider)
    }
}

private struct PlayerSurface: UIViewRepresentable {
    let player: AVPlayer

    func makeUIView(context: Context) -> PreviewLayerView {
        let view = PreviewLayerView()
        view.playerLayer.videoGravity = .resizeAspect
        view.playerLayer.player = player
        return view
    }

    func updateUIView(_ view: PreviewLayerView, context: Context) {
        if view.playerLayer.player !== player { view.playerLayer.player = player }
    }

    static func dismantleUIView(_ view: PreviewLayerView, coordinator: ()) {
        view.playerLayer.player = nil
    }
}

private final class PreviewLayerView: UIView {
    override class var layerClass: AnyClass { AVPlayerLayer.self }
    var playerLayer: AVPlayerLayer { layer as! AVPlayerLayer }
}
