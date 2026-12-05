import Foundation

struct InlineSubtitleStyle: Codable, Hashable {
    let startIndex: Int
    let length: Int
    let style: SubtitleAppearance
}
