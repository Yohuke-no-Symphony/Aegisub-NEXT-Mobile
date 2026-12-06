import Foundation

struct ProjectFrame: Decodable {
    let width: Int
    let height: Int
    let cues: [SubtitleCue]
}
