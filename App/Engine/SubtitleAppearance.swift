import SwiftUI

struct SubtitleAppearance: Codable, Hashable {
    var fontFamily: String?
    var fontSize: Double?
    var bold: Bool?
    var italic: Bool?
    var underline: Bool?
    var outlineWidth: Double?
    var colorHex: String?
    var outlineColorHex: String?
    var position: String?
    var strikethrough: Bool?
    var letterSpacing: Double?
    var fillBlur: Double?
    var outlineBlur: Double?
    var shadowX: Double?
    var shadowY: Double?
    var shadowBlur: Double?
    var shadowColorHex: String?

    var verticalPosition: Double {
        switch position {
        case let value? where value.hasPrefix("TOP"): 0.12
        case let value? where value.hasPrefix("MIDDLE"): 0.5
        default: 0.89
        }
    }

    var heading: String {
        [fontFamily, fontSize.map { String(format: "%g", $0) }].compactMap { $0 }.joined(separator: " · ")
    }
}
