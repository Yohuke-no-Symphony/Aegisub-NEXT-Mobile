import Foundation

struct SubtitleTrack: Decodable, Identifiable, Hashable {
    let id: String
    let name: String
    let cues: [SubtitleCue]
    let speakerId: UUID?
}
