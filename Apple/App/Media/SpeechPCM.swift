import AVFoundation
import Foundation

/// A task keeps this lease across suspension so changing tracks cannot unlink an in-flight input.
final class SpeechPCM: Sendable {
    private let source: URL
    private let trackID: CMPersistentTrackID
    private let modified: Date?
    private let size: Int?
    let file: URL
    let samples: Int64

    init(source: URL, trackID: CMPersistentTrackID, progress: @escaping @Sendable (Double) -> Void) async throws {
        self.source = source
        self.trackID = trackID
        let metadata = try source.resourceValues(forKeys: [.contentModificationDateKey, .fileSizeKey])
        modified = metadata.contentModificationDate
        size = metadata.fileSize
        let directory = URL.temporaryDirectory.appending(path: "speech-\(UUID())", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
        file = directory.appending(path: "audio.f32")
        do {
            samples = try await KoumoriAnalysis.writePCM(url: source, trackID: trackID, to: file, progress: progress)
        } catch {
            try? FileManager.default.removeItem(at: directory)
            throw error
        }
    }

    func matches(source: URL, trackID: CMPersistentTrackID) -> Bool {
        guard self.source == source, self.trackID == trackID,
              let metadata = try? source.resourceValues(forKeys: [.contentModificationDateKey, .fileSizeKey]),
              let output = try? file.resourceValues(forKeys: [.fileSizeKey]) else { return false }
        return metadata.contentModificationDate == modified && metadata.fileSize == size && output.fileSize == Int(samples) * 4
    }

    deinit {
        try? FileManager.default.removeItem(at: file.deletingLastPathComponent())
    }
}
