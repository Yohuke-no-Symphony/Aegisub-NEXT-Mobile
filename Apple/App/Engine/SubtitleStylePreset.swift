import Foundation

struct SubtitleStylePreset: Decodable, Identifiable, Hashable, Sendable {
    let id: String
    let name: String
    let style: SubtitleAppearance
}
