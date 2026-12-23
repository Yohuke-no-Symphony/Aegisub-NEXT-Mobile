import Foundation

nonisolated struct SpeechSegment: Codable, Identifiable, Sendable {
    var id: String
    var start: Double
    var end: Double
    var score: Double
    var text: String
    var speakerId: String?
    var speakerName: String?
    var speakerColor: String?
    var reviewReason: String?
    var isolatedAudioPath: String?
    var isOverlap: Bool?
    var canReviewTogether: Bool?
    var tooShort: Bool?
    var groupId: String?
    var recognizedSpeakerId: String?
}
