import Foundation

struct SubtitleStylePreset: Decodable, Identifiable, Hashable {
    let id: String
    let name: String
    let style: SubtitleAppearance
}
