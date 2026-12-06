import SwiftUI

struct WorkbenchDesign: Decodable, Sendable {
    private let colors: [String: [String]]
    private let metrics: [String: CGFloat]
    let phonePanels: [String]

    static let shared: Self = {
        guard let url = Bundle.main.url(forResource: "workbench-design", withExtension: "json") else {
            preconditionFailure("The shared workbench design resource is missing.")
        }
        do {
            return try JSONDecoder().decode(Self.self, from: Data(contentsOf: url))
        } catch {
            preconditionFailure("The shared workbench design resource is invalid: \(error)")
        }
    }()

    func metric(_ key: String) -> CGFloat {
        guard let value = metrics[key] else { preconditionFailure("Missing workbench metric: \(key)") }
        return value
    }

    func color(_ key: String) -> Color {
        guard let values = colors[key], values.count == 2,
              let light = UInt32(values[0], radix: 16), let dark = UInt32(values[1], radix: 16) else {
            preconditionFailure("Missing workbench color: \(key)")
        }
        return Color(uiColor: UIColor { trait in
            let rgb = trait.userInterfaceStyle == .dark ? dark : light
            return UIColor(red: Double(rgb >> 16 & 255) / 255, green: Double(rgb >> 8 & 255) / 255,
                           blue: Double(rgb & 255) / 255, alpha: 1)
        })
    }
}
