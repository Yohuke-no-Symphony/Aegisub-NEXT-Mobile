import SwiftUI

enum WorkbenchTheme {
    static let canvas = adaptive(light: 0xE8EDF2, dark: 0x111417)
    static let panel = adaptive(light: 0xF8FAFC, dark: 0x1B1D22)
    static let inset = adaptive(light: 0xEDF2F5, dark: 0x15171C)
    static let separator = adaptive(light: 0xBCC7D1, dark: 0x303840)
    static let defaultAccent = adaptive(light: 0x0B6852, dark: 0x13856B)
    @MainActor static var accent: Color { MobileSettings.shared.accentColor }
    static let secondaryTrack = adaptive(light: 0x65539A, dark: 0xBAADE8)
    static let warning = adaptive(light: 0x95510D, dark: 0xF2B873)
    static let timelineSnapFill = adaptive(light: 0x395EAC, dark: 0x4D90FF).opacity(0.17)
    static let timelineSnapBorder = adaptive(light: 0x305DAD, dark: 0x9DC4FF)

    private static func adaptive(light: UInt32, dark: UInt32) -> Color {
        Color(uiColor: UIColor { trait in
            let rgb = trait.userInterfaceStyle == .dark ? dark : light
            return UIColor(red: Double(rgb >> 16 & 255) / 255, green: Double(rgb >> 8 & 255) / 255,
                           blue: Double(rgb & 255) / 255, alpha: 1)
        })
    }
}
