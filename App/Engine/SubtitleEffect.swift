import Foundation

struct SubtitleEffect: Codable, Hashable, Identifiable {
    let id: String
    let name: String
    let source: String
    let start: MediaTimestamp
    let end: MediaTimestamp
    let isEnabled: Bool
    let parameters: [EffectParameter]
}
