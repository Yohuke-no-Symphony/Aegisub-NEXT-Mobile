import SwiftUI

enum EffectSection: String, CaseIterable, Identifiable {
    case editing, library, canvas

    var id: Self { self }
    var title: LocalizedStringKey {
        switch self {
        case .editing: "特效编辑"
        case .library: "特效库"
        case .canvas: "蒙版与图形"
        }
    }
}
