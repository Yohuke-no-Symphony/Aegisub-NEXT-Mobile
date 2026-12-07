import Foundation

struct SubtitleEffectPreset: Decodable, Identifiable, Hashable, Sendable {
    let id: String
    let name: String
    let source: String
}
