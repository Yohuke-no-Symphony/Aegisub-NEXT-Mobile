import XCTest
@testable import AegiNextMobile

final class TimelineWorkspaceTests: XCTestCase {
    func testSelectionNormalizesBackwardsAndIntersectsPlayableMedia() throws {
        let selection = try XCTUnwrap(TimelineRange(8.5, 2.25))
        XCTAssertEqual(selection.start, 2.25)
        XCTAssertEqual(selection.end, 8.5)
        XCTAssertEqual(selection.mediaRange(offset: -3, duration: 5), 0..<5)
        XCTAssertNil(selection.mediaRange(offset: 5, duration: 5))
        XCTAssertNil(TimelineRange(1, 1))
        XCTAssertNil(TimelineRange(.infinity, 1))
    }

    func testDragOffsetFormattingChangesUnitsAfterRounding() {
        XCTAssertEqual(TimelineDragOffset.format(seconds: -0.300), "-300ms")
        XCTAssertEqual(TimelineDragOffset.format(seconds: 3.139), "+3.139s")
        XCTAssertEqual(TimelineDragOffset.format(seconds: -89.122), "-1:29.122")
        XCTAssertEqual(TimelineDragOffset.format(seconds: 3600.123), "+1:00:00.123")
        XCTAssertEqual(TimelineDragOffset.format(seconds: 0.9996), "+1.000s")
        XCTAssertEqual(TimelineDragOffset.format(seconds: -0.0002), "0ms")
    }

    @MainActor
    func testSaveCopyCarriesWorkspaceStateWithoutEditingProjectContent() async throws {
        let root = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        let sourceDirectory = root.appending(path: "Source", directoryHint: .isDirectory)
        let targetDirectory = root.appending(path: "Target", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: sourceDirectory, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: targetDirectory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }

        let suite = "workspace-tests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let engine = try EngineSession()
        let source = sourceDirectory.appending(path: "Original.aeginext")
        let original = try engine.save()
        try original.write(to: source)

        let session = WorkbenchSession(directory: root.appending(path: "Private"), defaults: defaults)
        session.prepareWelcome(windowID: "timeline-workspace")
        await session.openProject(source)
        XCTAssertFalse(session.containsUnsavedWork)
        session.setLoopPlayback(true)
        session.setFollowPlayback(false)
        session.seek(1.25)
        XCTAssertFalse(session.containsUnsavedWork)

        try await session.saveCopy(in: targetDirectory, named: "Copy", overwrite: false)
        let target = try XCTUnwrap(session.projectURL)
        let projectID = try XCTUnwrap(session.snapshot?.id)
        let active = try session.engine()
        let copied = await ProjectWorkspaceStore.shared.read(
            .init(projectId: projectID, project: target, directoryAccess: targetDirectory,
                  privateDirectory: root.appending(path: "AnotherHost")), engine: active)
        XCTAssertTrue(copied.state.loopPlayback)
        XCTAssertFalse(copied.state.followPlayback)
        XCTAssertEqual(copied.state.position?.seconds, 1.25)
        XCTAssertEqual(try Data(contentsOf: source), original)
        XCTAssertFalse(session.containsUnsavedWork)
    }

    func testPrivatePendingFieldsMergeWhenDirectoryBecomesAvailable() async throws {
        let root = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }

        let engine = try EngineSession()
        let snapshot = try engine.state(library: root)
        let project = root.appending(path: "Test.aeginext")
        let privateDirectory = root.appending(path: "Private")
        let granted = ProjectWorkspaceStore.Location(projectId: snapshot.id, project: project, directoryAccess: root,
                                                    privateDirectory: privateDirectory)
        let local = ProjectWorkspaceStore.Location(projectId: snapshot.id, project: project, directoryAccess: nil,
                                                  privateDirectory: privateDirectory)
        let anotherClient = ProjectWorkspaceStore.Location(projectId: snapshot.id, project: project, directoryAccess: root,
                                                          privateDirectory: root.appending(path: "Other"))
        let store = ProjectWorkspaceStore()
        var state = ProjectWorkspaceState()
        state.followPlayback = false
        await store.write(state, fields: [.followPlayback], to: granted, engine: engine)
        state.loopPlayback = true
        await store.write(state, fields: [.loopPlayback], to: local, engine: engine)
        let pending = await store.read(local, engine: engine)
        XCTAssertTrue(pending.state.loopPlayback)
        XCTAssertFalse(pending.state.followPlayback)

        var remoteChanges = ProjectWorkspaceState()
        remoteChanges.position = MediaTimestamp(seconds: 11)
        await store.write(remoteChanges, fields: [.position], to: anotherClient, engine: engine)
        let merged = await store.read(granted, engine: engine)
        XCTAssertTrue(merged.state.loopPlayback)
        XCTAssertFalse(merged.state.followPlayback)
        XCTAssertEqual(merged.state.position?.seconds, 11)

        let reopened = await store.read(anotherClient, engine: engine)
        XCTAssertEqual(reopened.state, merged.state)
        XCTAssertFalse(FileManager.default.fileExists(atPath: project.path))
    }
}
