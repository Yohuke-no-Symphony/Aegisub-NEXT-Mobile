import Foundation

extension WorkbenchSession {
    func prepareSubtitleExport(trackID: String?, format: SubtitleExportFormat) async throws -> SubtitleExportReview {
        let project = try bytes()
        let source = try engine()
        let revision = previewRevision
        let access = projectDirectoryAccessURL
        let request = SubtitleExportRequest(format: format, trackId: trackID, directory: libraryDirectory.path,
                                           projectDirectory: projectDirectoryURL?.path)
        let task = Task.detached(priority: .userInitiated) {
            try Task.checkCancellation()
            let scope = access.map(ScopedFileAccess.init)
            defer { withExtendedLifetime(scope) {} }
            let preparation = try EngineSession()
            _ = try preparation.open(project)
            return try preparation.query(request, as: SubtitleExportReview.self)
        }
        let result = try await withTaskCancellationHandler { try await task.value } onCancel: { task.cancel() }
        try Task.checkCancellation()
        guard try engine() === source, previewRevision == revision else {
            throw EngineError(message: "工程内容已变化，请重新导出。")
        }
        return result
    }

    var exportResource: String {
        projectURL?.standardizedFileURL.absoluteString ?? recoveryURL.path
    }

    func makeVideoExport(trackIDs: Set<String>, options: BurnInOptions) throws -> VideoExportPreparation {
        guard let source = media.sourceURL, let video = media.selectedVideoTrackID, !media.isAudioOnly else {
            throw MediaError.noVideo
        }
        return VideoExportPreparation(resource: exportResource, title: title, project: try bytes(),
                                      projectDirectory: projectDirectoryURL, projectAccess: projectDirectoryAccessURL,
                                      libraryDirectory: libraryDirectory, mediaURL: source, videoTrackID: video,
                                      audioTrackID: media.selectedAudioTrackID, trackIDs: trackIDs, options: options,
                                      linkedImageAccess: imageGrants.urls)
    }
}
