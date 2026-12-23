import SwiftUI

enum ResourceLibraryPage: CaseIterable, Identifiable {
    case styles, effects, voices, videoPresets, transfer

    var id: Self { self }

    var title: LocalizedStringKey {
        switch self {
        case .styles: "样式"
        case .effects: "特效脚本"
        case .voices: "角色声库"
        case .videoPresets: "压制预设"
        case .transfer: "导入与导出"
        }
    }

    var accessibilityID: String {
        switch self {
        case .styles: "library.styles"
        case .effects: "library.effects"
        case .voices: "library.voices"
        case .videoPresets: "library.videoPresets"
        case .transfer: "library.transfer"
        }
    }
}

struct ResourceLibraryRoute: Identifiable {
    let id = UUID()
    var page: ResourceLibraryPage = .styles
    var script: EffectScriptDraft?
}
