import AVFoundation
import CoreImage
import CoreText
import Foundation

final class SubtitleFrameCompositor: @unchecked Sendable {
    private let lock = NSLock()
    private var cues: [SubtitleOverlayCue]
    private var provider: SubtitleFrameProvider?
    private var imageProvider: SubtitleImageProvider?
    private var cachedFrame: OverlayFrame?
    private let strictSharedRenderer: Bool

    init(cues: [SubtitleOverlayCue] = [], provider: SubtitleFrameProvider? = nil,
         imageProvider: SubtitleImageProvider? = nil, strictSharedRenderer: Bool = false) {
        self.cues = cues
        self.provider = provider
        self.imageProvider = imageProvider
        self.strictSharedRenderer = strictSharedRenderer
    }

    func update(cues: [SubtitleOverlayCue], provider: SubtitleFrameProvider?, imageProvider: SubtitleImageProvider?) {
        lock.withLock {
            self.cues = cues
            self.provider = provider
            self.imageProvider = imageProvider
            cachedFrame = nil
        }
    }

    func composition(for asset: AVAsset, isolation: isolated (any Actor)? = #isolation) async throws -> AVVideoComposition {
        try await AVVideoComposition(applyingFiltersTo: asset) { [self] parameters in
            let source = parameters.sourceImage
            let extent = source.extent
            guard let overlay = try renderFrame(time: parameters.compositionTime.seconds, size: extent.size) else {
                return AVCIImageFilteringResult(resultImage: source, ciContext: nil)
            }
            let positioned = CIImage(cgImage: overlay)
                .transformed(by: CGAffineTransform(scaleX: extent.width / Double(overlay.width),
                                                   y: extent.height / Double(overlay.height)))
                .transformed(by: CGAffineTransform(translationX: extent.minX, y: extent.minY))
            return AVCIImageFilteringResult(resultImage: positioned.composited(over: source), ciContext: nil)
        }
    }

    func makeOverlay(time: Double, size: CGSize) -> CGImage? {
        try? renderFrame(time: time, size: size)
    }

    private func renderFrame(time: Double, size: CGSize) throws -> CGImage? {
        guard time.isFinite, size.width.isFinite, size.height.isFinite,
              (1...8192).contains(size.width), (1...8192).contains(size.height) else {
            return nil
        }
        let (storedCues, frameProvider, renderImage) = lock.withLock { (cues, provider, imageProvider) }
        do {
            if let image = try renderImage?(time) { return image }
        } catch {
            if strictSharedRenderer { throw error }
        }
        let active = (frameProvider?(time) ?? storedCues).filter {
            $0.start <= time && time < $0.end && !$0.text.isEmpty
        }
        guard !active.isEmpty else { return nil }
        let cacheable = active.allSatisfy { $0.motion == .none }
        if cacheable, let frame = lock.withLock({ cachedFrame }), frame.size == size, frame.cues == active {
            return frame.image
        }
        guard let colorSpace = CGColorSpace(name: CGColorSpace.sRGB),
              let context = CGContext(data: nil, width: Int(size.width.rounded()), height: Int(size.height.rounded()),
                                      bitsPerComponent: 8, bytesPerRow: 0, space: colorSpace,
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else {
            return nil
        }
        for cue in active {
            draw(cue, at: time, size: size, in: context)
        }
        let image = context.makeImage()
        if cacheable, let image {
            lock.withLock { cachedFrame = OverlayFrame(size: size, cues: active, image: image) }
        }
        return image
    }

    private func draw(_ cue: SubtitleOverlayCue, at time: Double, size: CGSize, in context: CGContext) {
        let pixelScale = size.height / 1080
        let fontSize = max(1, cue.fontSize * pixelScale)
        let attributes = attributes(for: cue, fontSize: fontSize)
        let styled = NSMutableAttributedString(string: cue.text, attributes: attributes)
        for run in cue.runs where run.location >= 0 && run.length > 0 && run.location < styled.length {
            let range = NSRange(location: run.location, length: min(run.length, styled.length - run.location))
            var overrides: [NSAttributedString.Key: Any] = [:]
            if let color = run.colorHex { overrides[key(kCTForegroundColorAttributeName)] = Self.color(color) }
            if let color = run.outlineColorHex { overrides[key(kCTStrokeColorAttributeName)] = Self.color(color) }
            if let outline = run.outlineWidth {
                overrides[key(kCTStrokeWidthAttributeName)] = -100 * outline * pixelScale / fontSize
            }
            if run.isBold != nil || run.isItalic != nil {
                overrides[key(kCTFontAttributeName)] = font(cue.fontName, size: fontSize,
                                                            bold: run.isBold ?? cue.isBold, italic: run.isItalic ?? cue.isItalic)
            }
            if let underline = run.isUnderlined { overrides[key(kCTUnderlineStyleAttributeName)] = underline ? 1 : 0 }
            styled.addAttributes(overrides, range: range)
        }

        let elapsed = time - cue.start
        var alpha = cue.opacity
        var verticalOffset = -cue.offsetY * pixelScale
        var scale = 1.0
        switch cue.motion {
        case .none:
            break
        case .fade(let seconds):
            alpha *= progress(elapsed, seconds)
        case .slide(let seconds, let distance):
            verticalOffset -= (1 - progress(elapsed, seconds)) * distance * pixelScale
        case .pop(let seconds, let initialScale):
            scale = initialScale + (1 - initialScale) * (1 - pow(1 - progress(elapsed, seconds), 3))
        }
        let lines = textLines(styled, width: size.width * 0.92)
        context.saveGState()
        context.setAlpha(min(1, max(0, alpha)))
        context.translateBy(x: size.width * cue.horizontalPosition + cue.offsetX * pixelScale,
                            y: size.height * (1 - cue.position) + verticalOffset)
        context.rotate(by: -cue.rotation * .pi / 180)
        context.scaleBy(x: scale * cue.scaleX, y: scale * cue.scaleY)
        context.textMatrix = .identity
        for (index, line) in lines.enumerated() {
            let lineWidth = CTLineGetTypographicBounds(line, nil, nil, nil)
            context.textPosition = CGPoint(x: -lineWidth / 2, y: CGFloat(lines.count - index - 1) * fontSize * 1.17)
            CTLineDraw(line, context)
        }
        context.restoreGState()
    }

    private func textLines(_ text: NSAttributedString, width: Double) -> [CTLine] {
        let typesetter = CTTypesetterCreateWithAttributedString(text)
        var lines: [CTLine] = []
        var offset = 0
        while offset < text.length {
            let count = max(1, CTTypesetterSuggestLineBreak(typesetter, offset, width))
            lines.append(CTTypesetterCreateLine(typesetter, CFRange(location: offset, length: count)))
            offset += count
        }
        return lines
    }

    private func attributes(for cue: SubtitleOverlayCue, fontSize: Double) -> [NSAttributedString.Key: Any] {
        [
            key(kCTFontAttributeName): font(cue.fontName, size: fontSize, bold: cue.isBold, italic: cue.isItalic),
            key(kCTForegroundColorAttributeName): Self.color(cue.colorHex),
            key(kCTStrokeColorAttributeName): Self.color(cue.outlineColorHex),
            key(kCTStrokeWidthAttributeName): -100 * cue.outlineWidth / max(1, cue.fontSize),
            key(kCTUnderlineStyleAttributeName): cue.isUnderlined ? 1 : 0
        ]
    }

    private func key(_ name: CFString) -> NSAttributedString.Key { NSAttributedString.Key(name as String) }

    private func font(_ family: String, size: Double, bold: Bool, italic: Bool) -> CTFont {
        let system = CTFontCreateUIFontForLanguage(.system, size, nil) ?? CTFontCreateWithName("Helvetica" as CFString, size, nil)
        let named = family.isEmpty ? system : CTFontCreateWithName(family as CFString, size, nil)
        var traits: CTFontSymbolicTraits = []
        if bold { traits.insert(.traitBold) }
        if italic { traits.insert(.traitItalic) }
        return CTFontCreateCopyWithSymbolicTraits(named, size, nil, traits, [.traitBold, .traitItalic]) ?? named
    }

    private func progress(_ elapsed: Double, _ seconds: Double) -> Double {
        min(1, max(0, elapsed / max(seconds, 0.01)))
    }

    static func color(_ hex: String) -> CGColor {
        let value = hex.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        let number = UInt64(value, radix: 16) ?? 0xFFFFFF
        let rgb = value.count == 8 ? number >> 8 : number
        let alpha = value.count == 8 ? Double(number & 255) / 255 : 1
        return CGColor(red: Double((rgb >> 16) & 255) / 255,
                       green: Double((rgb >> 8) & 255) / 255,
                       blue: Double(rgb & 255) / 255,
                       alpha: alpha)
    }
}

private struct OverlayFrame {
    let size: CGSize
    let cues: [SubtitleOverlayCue]
    let image: CGImage
}
