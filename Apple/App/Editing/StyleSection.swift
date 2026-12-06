import SwiftUI

enum StyleSection: String, CaseIterable, Identifiable {
    case current, library, rich

    var id: Self { self }
    var title: LocalizedStringKey {
        switch self {
        case .current: "当前样式"
        case .library: "样式库"
        case .rich: "富文本"
        }
    }
}
