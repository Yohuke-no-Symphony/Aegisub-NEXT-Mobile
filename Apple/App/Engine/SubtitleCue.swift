import Foundation

struct SubtitleCue: Decodable, Identifiable, Hashable {
    let id: String
    let layerId: String
    let start: MediaTimestamp
    let end: MediaTimestamp
    let text: String
    let styleName: String?
    let style: SubtitleAppearance?
    let inlineStyles: [InlineSubtitleStyle]?
    let effects: [SubtitleEffect]?
    let opacity: Double?
    let transform: CueTransform?
    let colorTagId: String?
    let karaoke: [SubtitleKaraokeClip]?
    let inactiveKaraoke: [SubtitleKaraokeClip]?
    let karaokeStyleSpans: [SubtitleKaraokeStyleSpan]?
    let karaokeHighlightStyle: SubtitleAppearance?
    let karaokePresetId: String?
    let karaokePresetName: String?
    let animationOffset: MediaTimestamp?
    let speakerId: UUID?
}
