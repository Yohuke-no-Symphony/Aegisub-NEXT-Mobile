import CoreGraphics
import Foundation

typealias SubtitleFrameProvider = @Sendable (Double) -> [SubtitleOverlayCue]
typealias SubtitleImageProvider = @Sendable (Double, CGSize) throws -> CGImage?

struct SubtitleOverlayRun: Sendable, Equatable {
    let location: Int
    let length: Int
    var colorHex: String? = nil
    var isBold: Bool? = nil
    var isItalic: Bool? = nil
    var isUnderlined: Bool? = nil
    var outlineWidth: Double? = nil
    var outlineColorHex: String? = nil
}

enum SubtitleMotion: Sendable, Equatable {
    case none
    case fade(seconds: Double)
    case slide(seconds: Double, distance: Double)
    case pop(seconds: Double, scale: Double)
}

struct SubtitleOverlayCue: Sendable, Equatable {
    let start: Double
    let end: Double
    let text: String
    var position: Double = 0.9
    var fontSize: Double = 52
    var colorHex: String = "#FFFFFF"
    var fontName: String = ""
    var isBold: Bool = true
    var isItalic: Bool = false
    var outlineWidth: Double = 3
    var motion: SubtitleMotion = .none
    var runs: [SubtitleOverlayRun] = []
    var outlineColorHex: String = "#111016"
    var isUnderlined: Bool = false
    var horizontalPosition: Double = 0.5
    var opacity: Double = 1
    var offsetX: Double = 0
    var offsetY: Double = 0
    var scaleX: Double = 1
    var scaleY: Double = 1
    var rotation: Double = 0
}
