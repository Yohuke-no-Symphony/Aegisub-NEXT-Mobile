import SwiftUI

enum ResourceLibraryPage: CaseIterable, Identifiable {
    case styles, effects, transfer

    var id: Self { self }

    var title: LocalizedStringKey {
        switch self {
        case .styles: "样式"
        case .effects: "特效脚本"
        case .transfer: "导入与导出"
        }
    }

    var accessibilityID: String {
        switch self {
        case .styles: "library.styles"
        case .effects: "library.effects"
        case .transfer: "library.transfer"
        }
    }
}

struct ResourceLibraryRoute: Identifiable {
    let id = UUID()
    var page: ResourceLibraryPage = .styles
    var script: EffectScriptDraft?
}
