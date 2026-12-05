import AVFoundation
import XCTest
@testable import AegiNextMobile

@MainActor
final class DurableVideoExportTests: XCTestCase {
    func testRestartRecoversPreparedJobAndUsesFrozenTrackSelection() async throws {
        let storage = try makeStorage()
        defer { try? FileManager.default.removeItem(at: storage.directory) }
        let source = try fixture()
        let id = UUID()
        let project = try EngineSession()
        let draft = try await submission(project: project, source: source, root: storage.directory)
        let job = try storage.prepare(draft, id: id, created: .now)
        let folder = storage.jobDirectory(id)
        let partial = folder.appending(path: ".aeginext-\(UUID().uuidString).mp4")
        try Data([0]).write(to: partial)
        _ = try project.apply(EngineCommand(kind: "undo"))
        let frozen = try EngineSession().open(Data(contentsOf: VideoExportJob.snapshotURL(in: folder)))
        XCTAssertEqual(frozen.tracks.map(\.id), job.trackIDs)
        XCTAssertEqual(frozen.tracks.flatMap(\.cues).map(\.text), ["冻结字幕"])

        XCTAssertFalse(FileManager.default.fileExists(atPath: storage.historyURL.path))
        let center = MobileTaskCenter(directory: storage.directory, permitsBackgroundProcessing: false)
        XCTAssertEqual(center.entry(id)?.state, .interrupted)
        XCTAssertTrue(center.canRetry(id))
        XCTAssertFalse(FileManager.default.fileExists(atPath: partial.path))
        XCTAssertEqual(center.retry(id), id)
        try await waitForState(.completed, center: center, id: id)
        let output = try XCTUnwrap(center.output(for: id))
        let tracks = try await AVURLAsset(url: output).loadTracks(withMediaType: .video)
        let size = try await XCTUnwrap(tracks.first).load(.naturalSize)
        XCTAssertEqual(size.height, 144)

        try FileManager.default.removeItem(at: storage.historyURL)
        let afterPublication = MobileTaskCenter(directory: storage.directory, permitsBackgroundProcessing: false)
        XCTAssertEqual(afterPublication.entry(id)?.state, .completed)
        XCTAssertEqual(afterPublication.output(for: id), output)
    }

    func testRetryRejectsDifferentFileAndReauthorizesOriginalContent() async throws {
        let storage = try makeStorage()
        defer { try? FileManager.default.removeItem(at: storage.directory) }
        let source = try fixture()
        let temporarySource = storage.directory.appending(path: "original.mp4")
        try FileManager.default.copyItem(at: source, to: temporarySource)
        let id = UUID()
        let draft = try await submission(project: EngineSession(), source: temporarySource, root: storage.directory)
        let job = try storage.prepare(draft, id: id, created: .now)
        try FileManager.default.removeItem(at: temporarySource)

        let center = MobileTaskCenter(directory: storage.directory, permitsBackgroundProcessing: false)
        XCTAssertEqual(center.retry(id), id)
        try await waitForState(.needsMedia, center: center, id: id)
        XCTAssertTrue(center.canAuthorize(id))
        XCTAssertFalse(center.canRetry(id))
        let impostor = storage.directory.appending(path: "impostor.mp4")
        var altered = try Data(contentsOf: source)
        altered[altered.startIndex] ^= 1
        try altered.write(to: impostor)
        do {
            _ = try await center.authorizeMedia(id, url: impostor)
            XCTFail("A file with different content must not replace the original media.")
        } catch VideoExportSource.Failure.changed {
            XCTAssertEqual(center.entry(id)?.state, .needsMedia)
        } catch {
            XCTFail("Unexpected source error: \(error)")
        }
        let restarted = try await center.authorizeMedia(id, url: source)
        XCTAssertEqual(restarted, id)
        try await waitForState(.completed, center: center, id: id)
        let updated = try VideoExportJob.read(from: storage.jobDirectory(id))
        XCTAssertEqual(updated.source.fingerprint, job.source.fingerprint)
        XCTAssertEqual(updated.source.url.path, source.path)
    }

    func testCancelledRetryCleansPartialOutputAndKeepsFrozenJob() async throws {
        let storage = try makeStorage()
        defer { try? FileManager.default.removeItem(at: storage.directory) }
        let id = UUID()
        let draft = try await submission(project: EngineSession(), source: fixture(), root: storage.directory)
        _ = try storage.prepare(draft, id: id, created: .now)
        let center = MobileTaskCenter(directory: storage.directory, permitsBackgroundProcessing: false)
        XCTAssertEqual(center.retry(id), id)
        let folder = storage.jobDirectory(id)
        let partial = folder.appending(path: ".aeginext-\(UUID().uuidString).mp4")
        try Data([0]).write(to: partial)
        center.cancel(id)
        try await waitForState(.cancelled, center: center, id: id)
        XCTAssertFalse(FileManager.default.fileExists(atPath: partial.path))
        XCTAssertNotNil(try VideoExportJob.read(from: folder))
        XCTAssertTrue(center.canRetry(id))
        XCTAssertNil(center.output(for: id))
    }

    func testRestoresLegacyOutputAndRemovesPartialMovie() throws {
        let storage = try makeStorage()
        defer { try? FileManager.default.removeItem(at: storage.directory) }
        let id = UUID()
        let folder = storage.jobDirectory(id)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
        let output = folder.appending(path: "Legacy video.mp4")
        let partial = folder.appending(path: ".aeginext-\(UUID().uuidString).mp4")
        try FileManager.default.copyItem(at: fixture(), to: output)
        try Data([0]).write(to: partial)
        let legacyHistory: [[String: Any]] = [[
            "id": id.uuidString,
            "kind": "videoExport",
            "resource": "fixture",
            "title": "Legacy video",
            "started": Date.now.timeIntervalSinceReferenceDate,
            "state": "running",
            "progress": 0.7
        ]]
        try JSONSerialization.data(withJSONObject: legacyHistory).write(to: storage.historyURL)

        let center = MobileTaskCenter(directory: storage.directory, permitsBackgroundProcessing: false)
        XCTAssertEqual(center.entry(id)?.state, .completed)
        XCTAssertEqual(center.output(for: id), output)
        XCTAssertFalse(FileManager.default.fileExists(atPath: partial.path))
    }

    private func submission(project: EngineSession, source: URL, root: URL) async throws -> VideoExportPreparation {
        let tracks = try await AVURLAsset(url: source).load(.tracks)
        let video = try XCTUnwrap(tracks.first { $0.mediaType == .video })
        let audio = try XCTUnwrap(tracks.first { $0.mediaType == .audio })
        let template = try project.apply(EngineCommand(kind: "appendTrack", name: "Included"))
        let selected = try XCTUnwrap(template.tracks.last?.id)
        let excluded = try XCTUnwrap(template.tracks.first?.id)
        let start = MediaTimestamp(seconds: 0)
        let end = MediaTimestamp(seconds: 1.3)
        _ = try project.apply(EngineCommand(kind: "appendCue", trackId: selected, text: "冻结字幕", start: start, end: end))
        _ = try project.apply(EngineCommand(kind: "appendCue", trackId: excluded, text: "不烧录", start: start, end: end))
        return VideoExportPreparation(resource: "fixture", title: "冻结",
                                      project: try project.save(), projectDirectory: nil, projectAccess: nil,
                                      libraryDirectory: root.appending(path: "library"), mediaURL: source,
                                      videoTrackID: video.trackID, audioTrackID: audio.trackID,
                                      trackIDs: [selected], options: BurnInOptions(height: 144, quality: .small))
    }

    private func fixture() throws -> URL {
        try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
    }

    private func makeStorage() throws -> VideoExportStorage {
        let directory = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
        return VideoExportStorage(directory: directory)
    }

    private func waitForState(_ desired: MobileTask.State, center: MobileTaskCenter, id: UUID) async throws {
        let clock = ContinuousClock()
        let deadline = clock.now + .seconds(15)
        while clock.now < deadline, let entry = center.entry(id), entry.state.isActive, entry.state != desired {
            try await Task.sleep(for: .milliseconds(20))
        }
        XCTAssertEqual(center.entry(id)?.state, desired, center.entry(id)?.detail ?? "No terminal task state.")
    }
}
