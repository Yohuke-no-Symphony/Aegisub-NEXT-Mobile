import Foundation

extension WorkbenchSession {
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
                                      audioTrackID: media.selectedAudioTrackID, trackIDs: trackIDs, options: options)
    }
}
