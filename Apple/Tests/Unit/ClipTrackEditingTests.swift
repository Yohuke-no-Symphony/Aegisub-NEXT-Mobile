import XCTest
@testable import AegiNextMobile

final class ClipTrackEditingTests: XCTestCase {
    func testMixedClipClipboardPreservesRationalSpacingAcrossTracksAndUndo() throws {
        let engine = try EngineSession()
        _ = try engine.apply(EngineCommand(kind: "appendTrack", name: "Shapes"))
        let created = try engine.apply(EngineCommand(kind: "appendTrack", name: "Target"))
        let tracks = created.tracks
        XCTAssertEqual(tracks.count, 3)
        let second = MediaTimestamp(seconds: 2)
        let source = try engine.apply(EngineCommand(kind: "appendCue", trackId: tracks[0].id, text: "复用文字",
                                                   start: MediaTimestamp(seconds: 1), end: second))
        let cue = try XCTUnwrap(source.tracks[0].cues.first)
        let shapeID = UUID().uuidString.lowercased()
        let shapeStart = MediaTimestamp(numerator: 7, denominator: 3)
        let combined = try engine.apply(SceneCommand(kind: "sceneCreateShape", layerId: shapeID, trackId: tracks[1].id,
                                                     start: shapeStart, end: MediaTimestamp(seconds: 3),
                                                     shape: "RECTANGLE", name: "Rectangle"))
        let initial = try engine.save()
        var copy = EngineCommand(kind: "copyClips", id: cue.layerId, trackId: tracks[0].id, ids: [cue.layerId, shapeID])
        copy.drafts = [cue.id: "复用文字·草稿"]
        _ = try engine.request(copy)
        XCTAssertEqual(try engine.save(), initial)
        XCTAssertThrowsError(try engine.apply(EngineCommand(kind: "pasteClips", trackId: tracks[2].id,
                                                            time: MediaTimestamp(seconds: 10))))
        XCTAssertThrowsError(try engine.apply(EngineCommand(kind: "pasteClips", trackId: tracks[0].id,
                                                            time: MediaTimestamp(seconds: 1))))
        XCTAssertEqual(try engine.save(), initial)

        let pasted = try engine.apply(EngineCommand(kind: "pasteClips", trackId: tracks[1].id,
                                                    time: MediaTimestamp(seconds: 10)))
        let selection = try XCTUnwrap(pasted.pastedClips)
        XCTAssertEqual(selection.layerIds.count, 2)
        XCTAssertFalse(selection.layerIds.contains(cue.layerId))
        XCTAssertFalse(selection.layerIds.contains(shapeID))
        let copiedCue = try XCTUnwrap(pasted.tracks[1].cues.first { $0.layerId == selection.primaryId })
        XCTAssertEqual(copiedCue.text, "复用文字·草稿")
        XCTAssertEqual(copiedCue.start, MediaTimestamp(numerator: 10, denominator: 1))
        let copiedShape = try XCTUnwrap(pasted.sceneTracks?[2].clips.first)
        XCTAssertTrue(selection.layerIds.contains(copiedShape.id))
        XCTAssertEqual(copiedShape.kind, "SHAPE")
        XCTAssertEqual(copiedShape.start, MediaTimestamp(numerator: 34, denominator: 3))
        XCTAssertEqual(copiedShape.end, MediaTimestamp(numerator: 12, denominator: 1))
        let undone = try engine.apply(EngineCommand(kind: "undo"))
        XCTAssertNil(undone.pastedClips)
        XCTAssertEqual(undone.sceneTracks?.flatMap(\.clips).map(\.id), combined.sceneTracks?.flatMap(\.clips).map(\.id))
        XCTAssertEqual(try engine.save(), initial)
        XCTAssertEqual(try engine.apply(EngineCommand(kind: "redo")).tracks[1].cues.first?.layerId, copiedCue.layerId)
        let sameTracks = try engine.apply(EngineCommand(kind: "pasteClips", time: MediaTimestamp(seconds: 20)))
        XCTAssertEqual(sameTracks.tracks[0].cues.last?.start, MediaTimestamp(numerator: 20, denominator: 1))
        XCTAssertEqual(sameTracks.sceneTracks?[1].clips.last?.start, MediaTimestamp(numerator: 64, denominator: 3))

        let other = try EngineSession()
        _ = try engine.open(other.save())
        XCTAssertThrowsError(try engine.apply(EngineCommand(kind: "pasteClips", time: MediaTimestamp(seconds: 1))))
    }

    func testTrackRenameReorderDeleteAreIndividuallyUndoable() throws {
        let engine = try EngineSession()
        let initial = try engine.apply(EngineCommand(kind: "appendTrack", name: "B"))
        let track = try XCTUnwrap(initial.tracks.last)
        let original = try engine.apply(EngineCommand(kind: "appendCue", trackId: track.id, text: "保留",
                                                      start: MediaTimestamp(seconds: 1), end: MediaTimestamp(seconds: 2)))
        let cueID = try XCTUnwrap(original.tracks.last?.cues.first?.id)
        let named = try engine.apply(EngineCommand(kind: "renameTrack", trackId: track.id, name: "双语"))
        XCTAssertEqual(named.tracks.last?.name, "双语")
        let moved = try engine.apply(EngineCommand(kind: "moveTrack", trackId: track.id, index: 0))
        XCTAssertEqual(moved.tracks.first?.cues.first?.id, cueID)
        let deleted = try engine.apply(EngineCommand(kind: "removeTrack", trackId: track.id))
        XCTAssertFalse(deleted.tracks.contains { $0.id == track.id })
        XCTAssertEqual(try engine.apply(EngineCommand(kind: "undo")).tracks.first?.cues.first?.id, cueID)
        XCTAssertEqual(try engine.apply(EngineCommand(kind: "undo")).tracks.last?.id, track.id)
        XCTAssertEqual(try engine.apply(EngineCommand(kind: "undo")).tracks.last?.name, "B")
    }

    @MainActor
    func testTrackVisibilityPersistsPerWindowAndDefaultsExportWithoutChangingProject() async throws {
        let directory = FileManager.default.temporaryDirectory.appending(path: UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let suite = "aeginext.trackVisibility.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let engine = try EngineSession()
        let initial = try engine.apply(EngineCommand(kind: "appendTrack", name: "Second"))
        for track in initial.tracks {
            _ = try engine.apply(EngineCommand(kind: "appendCue", trackId: track.id, text: track.name,
                                               start: MediaTimestamp(seconds: 0), end: MediaTimestamp(seconds: 2)))
        }
        let firstID = try XCTUnwrap(initial.tracks.first?.id)
        let secondID = try XCTUnwrap(initial.tracks.last?.id)
        let document = directory.appending(path: "Fixture.aeginext")
        let project = try engine.save()
        try project.write(to: document)

        let first = WorkbenchSession(directory: directory, defaults: defaults)
        first.initialize(windowID: "first")
        await first.openProject(document)
        XCTAssertNil(first.visiblePreviewTrackIDs)
        let target = try XCTUnwrap(first.trackManagementTarget(firstID))
        first.setTrackVisibility(target, visible: false)
        XCTAssertEqual(first.visiblePreviewTrackIDs, [secondID])
        XCTAssertEqual(first.defaultExportTrackIDs, [secondID])
        let frame = try XCTUnwrap(first.frameProvider(trackIDs: first.visiblePreviewTrackIDs))
        XCTAssertEqual(frame(1).map(\.text), ["Second"])
        XCTAssertEqual(try first.bytes(), project)

        let restored = WorkbenchSession(directory: directory, defaults: defaults)
        await restored.restorePreviousProject(windowID: "first")
        XCTAssertEqual(restored.defaultExportTrackIDs, [secondID])
        let second = WorkbenchSession(directory: directory, defaults: defaults)
        second.initialize(windowID: "second")
        await second.openProject(document)
        XCTAssertEqual(second.defaultExportTrackIDs, [firstID, secondID])
        first.setTrackVisibility(try XCTUnwrap(first.trackManagementTarget(secondID)), visible: false)
        XCTAssertEqual(first.visiblePreviewTrackIDs, [])
        XCTAssertTrue(try XCTUnwrap(first.frameProvider(trackIDs: first.visiblePreviewTrackIDs))(1).isEmpty)
        XCTAssertTrue(first.defaultExportTrackIDs.isEmpty)
    }
}
