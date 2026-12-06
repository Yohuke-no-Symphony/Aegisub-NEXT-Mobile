import AVFoundation
import Foundation

struct VideoExportPreparation: Sendable {
    let resource: String
    let title: String
    let project: Data
    let projectDirectory: URL?
    let projectAccess: URL?
    let libraryDirectory: URL
    let mediaURL: URL
    let videoTrackID: CMPersistentTrackID
    let audioTrackID: CMPersistentTrackID?
    let trackIDs: Set<String>
    let options: BurnInOptions
    var linkedImageAccess: [URL] = []

    private struct FreezeRequest: Encodable {
        let kind = "freezeExport"
        let projectDirectory: String?
        let target: String
        let directory: String
        let ids: [String]
    }

    func write(id: UUID, created: Date, to staging: URL) throws -> VideoExportJob {
        let access = projectAccess?.startAccessingSecurityScopedResource() == true
        let imageAccess = linkedImageAccess.map(ScopedFileAccess.init)
        defer { withExtendedLifetime(imageAccess) {} }
        defer { if access { projectAccess?.stopAccessingSecurityScopedResource() } }

        try FileManager.default.createDirectory(at: staging, withIntermediateDirectories: false,
                                                attributes: [.protectionKey: FileProtectionType.completeUntilFirstUserAuthentication])
        try Task.checkCancellation()
        let core = try EngineSession()
        _ = try core.open(project)
        let request = FreezeRequest(projectDirectory: projectDirectory?.path, target: staging.path,
                                    directory: libraryDirectory.path, ids: trackIDs.sorted())
        let snapshot = try core.queryData(request)
        try snapshot.write(to: VideoExportJob.snapshotURL(in: staging), options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
        try Task.checkCancellation()
        let source = try VideoExportSource.capture(url: mediaURL, projectAccess: projectAccess)
        let job = VideoExportJob(id: id, resource: resource, title: title, created: created, source: source,
                                 videoTrackID: videoTrackID, audioTrackID: audioTrackID,
                                 trackIDs: request.ids, options: options)
        try job.write(to: staging)
        return job
    }
}
