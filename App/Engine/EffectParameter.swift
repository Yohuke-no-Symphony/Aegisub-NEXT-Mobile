import Foundation

struct EffectParameter: Codable, Hashable, Identifiable {
    let key: String
    let kind: String
    var value: EngineScalar

    var id: String { key }
}
