import Foundation

struct SubtitleImportReview: Identifiable {
    let fileName: String
    let details: SubtitleImportDetails
    let target: EngineSession
    let preparation: EngineSession
    let revision: UInt64

    var id: String { details.id }
}

struct SubtitleImportDetails: Decodable, Sendable {
    let id: String
    let fingerprint: String
    let subtitleCount: Int
    let graphicCount: Int
    let firstLayerId: String
    let tracks: [String]
    let samples: [Sample]
    let diagnostics: [Diagnostic]

    struct Sample: Decodable, Identifiable, Sendable {
        let id: String
        let text: String
        let start: MediaTimestamp
        let end: MediaTimestamp
    }

    struct Diagnostic: Decodable, Sendable {
        let code: String
        let message: String
    }
}
