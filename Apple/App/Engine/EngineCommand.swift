import Foundation

struct EngineCommand: Encodable {
    let kind: String
    var id: String?
    var layerId: String?
    var trackId: String?
    var effectId: String?
    var presetId: String?
    var name: String?
    var text: String?
    var source: String?
    var start: MediaTimestamp?
    var end: MediaTimestamp?
    var time: MediaTimestamp?
    var style: SubtitleAppearance?
    var startIndex: Int?
    var length: Int?
    var index: Int?
    var parameters: [String: EngineScalar]?
    var isEnabled: Bool?
    var directory: String?
    var path: String?
    var projectPath: String?
    var audioOnly: Bool?
    var hasAudio: Bool?
    var videoStreamIndex: Int?
    var audioStreamIndex: Int?
    var projectDirectory: String?
    var previewWidth: Int?
    var previewHeight: Int?
    var outputWidth: Int?
    var outputHeight: Int?
    var ids: [String]?
    var secondId: String?
    var karaokeClipId: String?
    var linked: Bool?
    var karaokeState: String?
    var highlightKind: String?
    var colorTagId: String?
    var colorHex: String?
    var draftText: String?
    var drafts: [String: String]?
    var baseText: String?
    var textEdits: [SubtitleTextEdit]?
    var richDrafts: [String: RichSubtitleDraft]?
}
