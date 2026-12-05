import Foundation

enum SubtitleOverlayFactory {
    static func make(cue: SubtitleCue, stackIndex: Int, playbackOffset: Double,
                     width: Int, height: Int, applyTransform: Bool = false) -> SubtitleOverlayCue {
        let style = cue.style
        let vertical = style?.verticalPosition ?? 0.9
        let positioned = vertical > 0.7 ? max(0.5, vertical - Double(stackIndex) * 0.09) : vertical
        let x: Double
        if style?.position?.hasSuffix("LEFT") == true {
            x = 0.18
        } else if style?.position?.hasSuffix("RIGHT") == true {
            x = 0.82
        } else {
            x = 0.5
        }
        let transform = applyTransform ? cue.transform : nil
        return SubtitleOverlayCue(
            start: cue.start.seconds + playbackOffset,
            end: cue.end.seconds + playbackOffset,
            text: cue.text,
            position: positioned,
            fontSize: (style?.fontSize ?? 64) * 1080 / Double(max(height, 1)),
            colorHex: style?.colorHex ?? "#FFFFFF",
            fontName: style?.fontFamily ?? "HelveticaNeue",
            isBold: style?.bold ?? false,
            isItalic: style?.italic ?? false,
            outlineWidth: style?.outlineWidth ?? 2,
            runs: (cue.inlineStyles ?? []).map { run in
                SubtitleOverlayRun(
                    location: run.startIndex,
                    length: run.length,
                    colorHex: run.style.colorHex,
                    isBold: run.style.bold,
                    isItalic: run.style.italic,
                    isUnderlined: run.style.underline,
                    outlineWidth: run.style.outlineWidth,
                    outlineColorHex: run.style.outlineColorHex
                )
            },
            outlineColorHex: style?.outlineColorHex ?? "#111016",
            isUnderlined: style?.underline ?? false,
            horizontalPosition: x,
            opacity: cue.opacity ?? 1,
            offsetX: (transform?.x ?? 0) * 1920 / Double(max(width, 1)),
            offsetY: (transform?.y ?? 0) * 1080 / Double(max(height, 1)),
            scaleX: transform?.scaleX ?? 1,
            scaleY: transform?.scaleY ?? 1,
            rotation: transform?.rotation ?? 0
        )
    }
}
