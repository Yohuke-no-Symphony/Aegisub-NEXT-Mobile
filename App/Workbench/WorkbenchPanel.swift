import SwiftUI

enum WorkbenchPanel: String, Codable, CaseIterable, Identifiable {
    case preview, timeline, subtitles, styles, effects, assets, more

    static let phonePanels: [Self] = [.timeline, .subtitles, .styles, .effects, .more]

    var id: Self { self }

    var title: LocalizedStringKey {
        switch self {
        case .preview: "视频预览"
        case .timeline: "时间线"
        case .subtitles: "字幕"
        case .styles: "样式"
        case .effects: "特效"
        case .assets: "工程素材"
        case .more: "更多"
        }
    }

    var icon: String {
        switch self {
        case .preview: "rectangle.inset.filled"
        case .timeline: "timeline.selection"
        case .subtitles: "captions.bubble"
        case .styles: "paintbrush"
        case .effects: "sparkles"
        case .assets: "photo.stack"
        case .more: "ellipsis"
        }
    }
}
