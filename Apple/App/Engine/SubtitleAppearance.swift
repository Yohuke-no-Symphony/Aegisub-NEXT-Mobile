import SwiftUI

struct SubtitleAppearance: Codable, Hashable, Sendable {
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

    func changes(from current: SubtitleAppearance) -> SubtitleAppearance {
        func difference<Value: Equatable>(_ key: KeyPath<SubtitleAppearance, Value?>) -> Value? {
            self[keyPath: key] != current[keyPath: key] ? self[keyPath: key] : nil
        }
        let offsetChanged = shadowX != current.shadowX || shadowY != current.shadowY
        return SubtitleAppearance(
            fontFamily: difference(\.fontFamily), fontSize: difference(\.fontSize),
            bold: difference(\.bold), italic: difference(\.italic), underline: difference(\.underline),
            outlineWidth: difference(\.outlineWidth), colorHex: difference(\.colorHex),
            outlineColorHex: difference(\.outlineColorHex), position: difference(\.position),
            strikethrough: difference(\.strikethrough), letterSpacing: difference(\.letterSpacing),
            fillBlur: difference(\.fillBlur), outlineBlur: difference(\.outlineBlur),
            shadowX: offsetChanged ? shadowX ?? 2 : nil,
            shadowY: offsetChanged ? shadowY ?? 2 : nil,
            shadowBlur: difference(\.shadowBlur), shadowColorHex: difference(\.shadowColorHex)
        )
    }
}
