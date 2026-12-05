import SwiftUI

enum MobilePreviewQuality: Int, CaseIterable, Sendable {
    case lowest = 3
    case low = 0
    case standard = 1
    case high = 2

    var title: LocalizedStringKey {
        switch self {
        case .lowest: "低清 · 320p"
        case .low: "流畅 · 540p"
        case .standard: "标准 · 720p"
        case .high: "高清 · 1080p"
        }
    }

    var maximumSize: CGSize {
        switch self {
        case .lowest: CGSize(width: 568, height: 320)
        case .low: CGSize(width: 960, height: 540)
        case .standard: CGSize(width: 1280, height: 720)
        case .high: CGSize(width: 1920, height: 1080)
        }
    }

    func scale(for size: CGSize) -> CGFloat {
        guard size.width.isFinite, size.height.isFinite, size.width > 0, size.height > 0 else { return 0 }
        let limit = maximumSize
        return min(1, limit.width / size.width, limit.height / size.height)
    }

    func fittedSize(for size: CGSize) -> CGSize {
        let scale = scale(for: size)
        guard scale > 0 else { return .zero }
        return CGSize(width: max(1, (size.width * scale).rounded(.toNearestOrEven)),
                      height: max(1, (size.height * scale).rounded(.toNearestOrEven)))
    }
}
