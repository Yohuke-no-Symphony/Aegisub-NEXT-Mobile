import SwiftUI

enum EffectSection: String, CaseIterable, Identifiable {
    case editing, library

    var id: Self { self }
    var title: LocalizedStringKey {
        self == .editing ? "特效编辑" : "特效库"
    }
}
