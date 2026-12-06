import SwiftUI

enum DockPlacement: String, CaseIterable, Identifiable {
    case tab, left, right, above, below

    var id: Self { self }

    var title: LocalizedStringKey {
        switch self {
        case .tab: "放入标签组"
        case .left: "停靠左侧"
        case .right: "停靠右侧"
        case .above: "停靠上方"
        case .below: "停靠下方"
        }
    }

    var axis: DockAxis {
        switch self {
        case .left, .right, .tab: .horizontal
        case .above, .below: .vertical
        }
    }

    var first: Bool {
        self == .left || self == .above
    }
}
