import CoreGraphics
import Foundation

struct LibraryStylePreviewRequest: Encodable, Equatable, Sendable {
    let kind = "libraryStylePreview"
    let directory: String
    let presetId: String?
    let style: SubtitleAppearance
    let text: String
    let previewWidth = 640
    let previewHeight = 360
}

actor LibraryStylePreviewSession {
    private var session: EngineSession?

    func render(_ request: LibraryStylePreviewRequest) throws -> CGImage? {
        try Task.checkCancellation()
        if let session {
            return try session.renderLibraryStylePreview(request)
        }
        let engine = try EngineSession()
        session = engine
        return try engine.renderLibraryStylePreview(request)
    }
}
