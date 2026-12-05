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
    var parameters: [String: EngineScalar]?
    var isEnabled: Bool?
    var directory: String?
    var path: String?
    var projectPath: String?
    var audioOnly: Bool?
    var projectDirectory: String?
}
