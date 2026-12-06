import SwiftUI

enum StyleColor {
    static func color(_ hex: String?) -> Color {
        guard let hex else { return .white }
        let digits = hex.hasPrefix("#") ? hex.dropFirst() : hex[...]
        guard [6, 8].contains(digits.count), let value = UInt64(digits, radix: 16) else {
            return .white
        }
        let rgba = digits.count == 6 ? value << 8 | 255 : value
        return Color(red: Double(rgba >> 24 & 255) / 255, green: Double(rgba >> 16 & 255) / 255,
                     blue: Double(rgba >> 8 & 255) / 255, opacity: Double(rgba & 255) / 255)
    }

    static func hex(_ color: Color) -> String {
        var red = CGFloat.zero
        var green = CGFloat.zero
        var blue = CGFloat.zero
        var opacity = CGFloat.zero
        guard UIColor(color).getRed(&red, green: &green, blue: &blue, alpha: &opacity) else {
            return "#FFFFFF"
        }
        let components = [red, green, blue, opacity].map { Int((min(1, max(0, $0)) * 255).rounded()) }
        let rgb = String(format: "#%02X%02X%02X", components[0], components[1], components[2])
        return components[3] == 255 ? rgb : rgb + String(format: "%02X", components[3])
    }
}
