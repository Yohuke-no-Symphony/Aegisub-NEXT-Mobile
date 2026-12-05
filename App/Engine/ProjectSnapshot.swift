import Foundation

struct ProjectSnapshot: Decodable {
    let name: String
    let width: Int
    let height: Int
    let tracks: [SubtitleTrack]
    let canUndo: Bool
    let canRedo: Bool
    let media: ProjectMediaReference?
    let fontPaths: [ProjectFontReference]?
    let stylePresets: [SubtitleStylePreset]?
    let effectPresets: [SubtitleEffectPreset]?
}
