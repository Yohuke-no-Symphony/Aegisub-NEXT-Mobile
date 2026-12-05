import Foundation

struct SubtitleExportReview: Decodable, Sendable {
    let text: String
    let diagnostics: [SubtitleImportDetails.Diagnostic]
}

struct SubtitleExportRequest: Encodable, Sendable {
    let kind = "prepareSubtitleExport"
    let format: SubtitleExportFormat
    var trackId: String?
    var directory: String?
    var projectDirectory: String?
}
