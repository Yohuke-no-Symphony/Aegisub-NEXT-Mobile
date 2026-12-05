import Foundation
import UniformTypeIdentifiers

enum SubtitleExportFormat: String, CaseIterable, Encodable, Sendable {
    case ass, srt, lrc, enhancedLrc

    @MainActor var title: String {
        switch self {
        case .ass: "ASS"
        case .srt: "SRT"
        case .lrc: "LRC"
        case .enhancedLrc: String(localized: "增强 LRC", locale: MobileSettings.shared.locale)
        }
    }

    var contentType: UTType {
        switch self {
        case .ass: WorkbenchDocument.assType
        case .srt: WorkbenchDocument.srtType
        case .lrc, .enhancedLrc: WorkbenchDocument.lrcType
        }
    }
}
