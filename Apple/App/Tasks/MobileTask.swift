import Foundation

struct MobileTask: Codable, Identifiable {
    private enum CodingKeys: String, CodingKey {
        case id, kind, resource, title, started, state, progress, detail, outputFilename
    }

    enum Kind: String, Codable {
        case audioAnalysis
        case koumoriAnalysis
        case speechAnalysis
        case videoExport

        var title: String {
            switch self {
            case .audioAnalysis: String(localized: "音频分析")
            case .speechAnalysis: String(localized: "语音分析")
            case .koumoriAnalysis: String(localized: "Koumori 自动打轴")
            case .videoExport: String(localized: "视频压制")
            }
        }

        var icon: String {
            switch self {
            case .audioAnalysis: "waveform"
            case .speechAnalysis: "waveform.and.person.filled"
            case .koumoriAnalysis: "wand.and.stars"
            case .videoExport: "film.stack"
            }
        }
    }

    enum State: String, Codable {
        case preparing, queued, running, cancelling, completed, failed, cancelled, interrupted, needsMedia

        var isActive: Bool { self == .preparing || self == .queued || self == .running || self == .cancelling }
        var title: String {
            switch self {
            case .preparing: String(localized: "正在准备压制")
            case .queued: String(localized: "等待")
            case .running: String(localized: "处理中")
            case .cancelling: String(localized: "正在取消")
            case .completed: String(localized: "已完成")
            case .failed: String(localized: "失败")
            case .cancelled: String(localized: "已取消")
            case .interrupted: String(localized: "已中断")
            case .needsMedia: String(localized: "需要原素材")
            }
        }
    }

    let id: UUID
    let kind: Kind
    let resource: String
    let title: String
    let started: Date
    var state: State = .queued
    var progress: Double = 0
    var isBackgroundScheduled = false
    var detail: String?
    var outputFilename: String?
}
