import SwiftUI

enum StyleColor {
    static func color(_ hex: String?) -> Color {
        guard let hex, let value = UInt64(hex.trimmingCharacters(in: CharacterSet(charactersIn: "#")), radix: 16) else {
            return .white
        }
        return Color(red: Double(value >> 16 & 255) / 255,
                     green: Double(value >> 8 & 255) / 255,
                     blue: Double(value & 255) / 255)
    }

    static func hex(_ color: Color) -> String {
        var red = CGFloat.zero
        var green = CGFloat.zero
        var blue = CGFloat.zero
        var opacity = CGFloat.zero
        guard UIColor(color).getRed(&red, green: &green, blue: &blue, alpha: &opacity) else {
            return "#FFFFFF"
        }
        return String(format: "#%02X%02X%02X", Int((red * 255).rounded()),
                      Int((green * 255).rounded()), Int((blue * 255).rounded()))
    }
}
