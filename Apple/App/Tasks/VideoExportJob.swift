import AVFoundation
import Foundation

struct VideoExportJob: Codable, Sendable {
    static let currentVersion = 1
    var version = Self.currentVersion
    let id: UUID
    let resource: String
    let title: String
    let created: Date
    var source: VideoExportSource
    let videoTrackID: CMPersistentTrackID
    let audioTrackID: CMPersistentTrackID?
    let trackIDs: [String]
    let options: BurnInOptions

    var outputFilename: String {
        var name = title.replacingOccurrences(of: "/", with: "／").replacingOccurrences(of: ":", with: "：")
            .components(separatedBy: .controlCharacters).joined()
            .trimmingCharacters(in: .whitespacesAndNewlines)
        if name.isEmpty { name = "AegiNext" }
        if name.hasPrefix(".") { name = "AegiNext " + name }
        while name.utf8.count > 180 { name.removeLast() }
        return (name.isEmpty ? "AegiNext" : name) + ".mp4"
    }

    static func manifestURL(in directory: URL) -> URL {
        directory.appending(path: "export-job.json")
    }

    static func snapshotURL(in directory: URL) -> URL {
        directory.appending(path: "snapshot.aeginext")
    }

    func write(to directory: URL) throws {
        try JSONEncoder().encode(self).write(to: Self.manifestURL(in: directory),
                                            options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
    }

    static func read(from directory: URL) throws -> Self {
        let job = try JSONDecoder().decode(Self.self, from: Data(contentsOf: manifestURL(in: directory)))
        guard job.version == currentVersion, job.id.uuidString == directory.lastPathComponent else {
            throw CocoaError(.fileReadCorruptFile)
        }
        return job
    }

    func destination(in directory: URL) -> URL {
        directory.appending(path: outputFilename)
    }

    func finalizedOutput(in directory: URL) -> URL? {
        let output = destination(in: directory)
        guard let values = try? output.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey]),
              values.isRegularFile == true, values.isSymbolicLink != true, (values.fileSize ?? 0) > 0 else { return nil }
        return output
    }

    func run(in directory: URL, progress: @escaping @Sendable (Double) -> Void) async throws -> URL {
        let access = try source.accessVerified(stagingIn: directory)
        defer { access.close() }
        let core = try EngineSession()
        let project = try core.open(Data(contentsOf: Self.snapshotURL(in: directory), options: .mappedIfSafe))
        let library = directory.appending(path: "library", directoryHint: .isDirectory)
        _ = try core.state(library: library)
        let offset = project.media?.playbackOrigin?.seconds ?? 0
        let width = project.width
        let height = project.height
        let compositor: SubtitleFrameCompositor
        if core.hasSharedRenderer {
            let projectPath = directory.path
            compositor = SubtitleFrameCompositor(imageProvider: { time, frameSize in
                let output = SDRVideoBurner.dimensions(frameSize, height: options.height)
                let scale = min(1, output.width / Double(width), output.height / Double(height))
                return try core.renderBurnInOverlay(seconds: time - offset, width: max(1, Int((Double(width) * scale).rounded())),
                                                    height: max(1, Int((Double(height) * scale).rounded())), projectDirectory: projectPath)
            }, strictSharedRenderer: true)
        } else {
            await ProjectFontRegistry.register(project: Self.snapshotURL(in: directory), fonts: project.fontPaths ?? [], library: library)
            let trackOrder = Dictionary(uniqueKeysWithValues: project.tracks.enumerated().flatMap { index, track in
                track.cues.map { cue in (cue.layerId, index) }
            })
            compositor = SubtitleFrameCompositor(provider: { time in
                guard let frame = try? core.frame(seconds: time - offset) else { return [] }
                return frame.cues.compactMap { cue in
                    guard let index = trackOrder[cue.layerId] else { return nil }
                    return SubtitleOverlayFactory.make(cue: cue, stackIndex: index, playbackOffset: offset,
                                                       width: frame.width, height: frame.height, applyTransform: true)
                }
            })
        }
        let output = destination(in: directory)
        try await SDRVideoBurner.export(source: access.url, to: output, compositor: compositor, options: options,
                                       videoTrackID: videoTrackID, audioTrackID: audioTrackID, useTrackSelection: true,
                                       progress: progress)
        return output
    }
}
