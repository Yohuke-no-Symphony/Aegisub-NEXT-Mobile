import AVFoundation
import UIKit

@MainActor
final class PreviewSurfaceView: UIView {
    override class var layerClass: AnyClass { AVPlayerLayer.self }
    private var playerLayer: AVPlayerLayer { layer as! AVPlayerLayer }
    private let overlay = CALayer()
    private let queue = DispatchQueue(label: "org.aeginext.mobile.preview", qos: .userInitiated, autoreleaseFrequency: .workItem)
    private var canvas: CGSize = .zero
    private var configuration: PreviewOverlayConfiguration?
    private var renderer: SubtitleFrameCompositor?
    private var generation: UInt64 = 0
    private var rendering = false
    private var pendingTime: Double?
    private var requestedTime: Double?
    private var wasPlaying = false

    override init(frame: CGRect) {
        super.init(frame: frame)
        playerLayer.videoGravity = .resizeAspect
        overlay.name = "AegiNext.SubtitleOverlay"
        overlay.actions = ["contents": NSNull(), "position": NSNull(), "bounds": NSNull()]
        playerLayer.addSublayer(overlay)
        isUserInteractionEnabled = false
    }

    required init?(coder: NSCoder) { nil }

    func configure(player: AVPlayer?, canvas: CGSize, configuration: PreviewOverlayConfiguration,
                   makeRenderer: () -> SubtitleFrameCompositor) {
        if playerLayer.player !== player { playerLayer.player = player }
        self.canvas = canvas
        layoutOverlay()
        guard configuration != self.configuration else { return }
        self.configuration = configuration
        invalidateFrame()
        renderer = makeRenderer()
    }

    override func layoutSubviews() {
        super.layoutSubviews()
        layoutOverlay()
    }

    private func layoutOverlay() {
        guard canvas.width > 0, canvas.height > 0, !bounds.isEmpty else { return }
        let videoRect = playerLayer.videoRect
        overlay.frame = playerLayer.player != nil && !videoRect.isEmpty ? videoRect :
            AVMakeRect(aspectRatio: canvas, insideRect: bounds)
    }

    func request(time: Double, playing: Bool, frameRate: Double) {
        guard time.isFinite else { return }
        if let previous = requestedTime {
            if playing == wasPlaying && (time == previous || playing && time >= previous &&
                floor(time * frameRate) == floor(previous * frameRate)) { return }
            if !playing || time < previous || time - previous > max(0.15, 2 / max(1, frameRate)) {
                invalidateFrame()
            }
        }
        requestedTime = time
        wasPlaying = playing
        pendingTime = time
        renderNext()
    }

    func stop() {
        invalidateFrame()
        renderer = nil
        configuration = nil
        playerLayer.player = nil
    }

    private func invalidateFrame() {
        generation &+= 1
        requestedTime = nil
        pendingTime = nil
        overlay.contents = nil
    }

    private func renderNext() {
        guard !rendering, let time = pendingTime, let renderer, let size = configuration?.size else { return }
        rendering = true
        pendingTime = nil
        let revision = generation
        queue.async { [weak self] in
            let image = renderer.makeOverlay(time: time, size: size)
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                if revision == generation { overlay.contents = image }
                rendering = false
                renderNext()
            }
        }
    }
}
