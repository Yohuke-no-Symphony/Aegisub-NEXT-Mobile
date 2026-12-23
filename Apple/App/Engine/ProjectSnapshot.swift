import Foundation

struct ProjectSnapshot: Decodable {
    let id: String
    let name: String
    let width: Int
    let height: Int
    let tracks: [SubtitleTrack]
    let speakers: [SpeechIdentity]?
    let sceneTracks: [SceneTimelineTrack]?
    let canUndo: Bool
    let canRedo: Bool
    let media: ProjectMediaReference?
    let fontPaths: [ProjectFontReference]?
    let assetLibrary: ProjectAssetLibrary?
    let stylePresets: [SubtitleStylePreset]?
    let effectPresets: [SubtitleEffectPreset]?
    let colorTags: [SubtitleColorTag]?
    let pastedClips: PastedClips?
    let clipEditRejected: Bool?
}
