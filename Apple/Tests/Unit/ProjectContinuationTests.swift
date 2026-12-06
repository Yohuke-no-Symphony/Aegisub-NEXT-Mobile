import AVFoundation
import XCTest
import Foundation
@testable import AegiNextMobile

@MainActor
final class ProjectContinuationTests: XCTestCase {
    func testWelcomeDefersOpeningCleanProjectUntilSelectedAndRestoresPosition() async throws {
        let root = try makeWorkspace()
        defer { try? FileManager.default.removeItem(at: root) }
        let (name, defaults) = try testDefaults()
        defer { defaults.removePersistentDomain(forName: name) }
        let location = root.appending(path: "Cases", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: location, withIntermediateDirectories: true)

        let first = WorkbenchSession(directory: root, defaults: defaults)
        first.initialize(windowID: "clean")
        first.addCue(start: 1, end: 4, text: "clean project")
        first.seek(2.375)
        try await first.saveCopy(in: location, named: "first.aeginext", overwrite: false)
        first.flushRecovery()
        XCTAssertFalse(first.hasPendingRecovery)

        let second = WorkbenchSession(directory: root, defaults: defaults)
        second.prepareWelcome(windowID: "clean")
        XCTAssertNil(second.snapshot)
        XCTAssertNil(second.projectURL)
        let entry = try XCTUnwrap(second.recentProjects.entries.first)
        XCTAssertTrue(second.isPreviousProject(entry))
        await second.restorePreviousProject(windowID: "clean", recent: entry)
        XCTAssertEqual(second.projectURL?.lastPathComponent, "first.aeginext")
        XCTAssertEqual(second.cue?.text, "clean project")
        XCTAssertEqual(second.cueID, first.cueID)
        XCTAssertEqual(second.projectTime, 2.375, accuracy: 0.001)
        XCTAssertFalse(second.containsUnsavedWork)
    }

    func testRecoveryKeepsDraftAndExplicitOpenUsesRequestedFile() async throws {
        let root = try makeWorkspace()
        defer { try? FileManager.default.removeItem(at: root) }
        let (name, defaults) = try testDefaults()
        defer { defaults.removePersistentDomain(forName: name) }
        let session = WorkbenchSession(directory: root, defaults: defaults)
        session.initialize(windowID: "drafts")
        session.addCue(start: 0.5, end: 4, text: "saved")
        try await session.saveCopy(in: root, named: "base", overwrite: false)
        let cue = try XCTUnwrap(session.cue)
        session.setDraftText("retained draft", for: cue)
        session.seek(1.75)
        session.flushRecovery()

        let recovered = WorkbenchSession(directory: root, defaults: defaults)
        recovered.prepareWelcome(windowID: "drafts")
        XCTAssertNil(recovered.snapshot)
        XCTAssertTrue(recovered.hasPendingRecovery)
        await recovered.restorePreviousProject(windowID: "drafts")
        XCTAssertEqual(recovered.draftText(for: try XCTUnwrap(recovered.cue)), "retained draft")
        XCTAssertEqual(recovered.projectTime, 1.75, accuracy: 0.001)
        XCTAssertTrue(recovered.containsUnsavedWork)

        let other = root.appending(path: "independent.aeginext")
        try EngineSession().save().write(to: other)
        let explicit = WorkbenchSession(directory: root, defaults: defaults)
        explicit.initialize(windowID: "drafts")
        explicit.prioritizeExplicitOpen()
        await explicit.openProject(other)
        await explicit.restorePreviousProject(windowID: "drafts")
        XCTAssertEqual(explicit.projectURL?.lastPathComponent, "independent.aeginext")
        XCTAssertNil(explicit.cue)
    }

    func testRecentHistoryMigratesReordersAndRemovesOnlyTheRecord() async throws {
        let root = try makeWorkspace()
        defer { try? FileManager.default.removeItem(at: root) }
        let (name, defaults) = try testDefaults()
        defer { defaults.removePersistentDomain(forName: name) }
        let first = root.appending(path: "First.aeginext")
        let second = root.appending(path: "Second.aeginext")
        let bytes = try EngineSession().save()
        try bytes.write(to: first)
        try bytes.write(to: second)
        defaults.set(first.path, forKey: "projectPath.legacy")
        defaults.set(WorkbenchProjectStorage.bookmark(first), forKey: "projectBookmark.legacy")

        let session = WorkbenchSession(directory: root, defaults: defaults)
        session.prepareWelcome(windowID: "another-window")
        XCTAssertEqual(session.recentProjects.entries.map(\.name), ["First"])
        await session.openProject(second)
        await session.openProject(first)
        await session.openProject(root.appending(path: "Missing.aeginext"))
        XCTAssertEqual(session.recentProjects.entries.map(\.name), ["First", "Second"])
        let reloaded = RecentProjectHistory(defaults: defaults)
        let entry = try XCTUnwrap(reloaded.entries.first)
        XCTAssertEqual(try WorkbenchProjectStorage.read(entry.accessURL), bytes)
        reloaded.remove(entry)
        XCTAssertEqual(RecentProjectHistory(defaults: defaults).entries.map(\.name), ["Second"])
        XCTAssertEqual(try Data(contentsOf: first), bytes)
    }

    func testExpiredBookmarkKeepsSavedProjectAndReauthorizationKeepsDraft() async throws {
        let root = try makeWorkspace()
        defer { try? FileManager.default.removeItem(at: root) }
        let (name, defaults) = try testDefaults()
        defer { defaults.removePersistentDomain(forName: name) }
        let first = WorkbenchSession(directory: root, defaults: defaults)
        first.initialize(windowID: "reauthorize")
        first.addCue(start: 1, end: 4, text: "cached clean")
        try await first.saveCopy(in: root, named: "original", overwrite: false)
        let original = try XCTUnwrap(first.projectURL)
        let moved = root.appending(path: "moved.aeginext")
        try FileManager.default.moveItem(at: original, to: moved)
        defaults.removeObject(forKey: "projectBookmark.reauthorize")

        let reopened = WorkbenchSession(directory: root, defaults: defaults)
        await reopened.restorePreviousProject(windowID: "reauthorize")
        let cue = try XCTUnwrap(reopened.cue)
        XCTAssertTrue(reopened.projectAccessNeedsRenewal)
        XCTAssertEqual(cue.text, "cached clean")
        reopened.setDraftText("keep through authorization", for: cue)
        await reopened.reauthorizeProject(moved)
        XCTAssertFalse(reopened.projectAccessNeedsRenewal)
        XCTAssertEqual(reopened.projectURL?.lastPathComponent, "moved.aeginext")
        XCTAssertEqual(reopened.draftText(for: cue), "keep through authorization")
        reopened.flushRecovery()
    }

    func testSharedSaveRebasesRelativeMediaAndFailureKeepsDraftsAndLocation() async throws {
        let root = try makeWorkspace()
        defer { try? FileManager.default.removeItem(at: root) }
        let sourceDirectory = root.appending(path: "source", directoryHint: .isDirectory)
        let targetDirectory = root.appending(path: "target", directoryHint: .isDirectory)
        for item in [sourceDirectory, targetDirectory] {
            try FileManager.default.createDirectory(at: item, withIntermediateDirectories: true)
        }

        let originalMedia = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let media = sourceDirectory.appending(path: "motion.mp4")
        try FileManager.default.copyItem(at: originalMedia, to: media)
        let file = sourceDirectory.appending(path: "first.aeginext")
        let core = try EngineSession()
        var bind = EngineCommand(kind: "bindMedia")
        bind.path = media.path
        bind.projectPath = file.path
        _ = try core.apply(bind)
        _ = try core.apply(ProjectSaveCommand(path: file.path, sourceDirectory: sourceDirectory.path, overwrite: false))
        let (name, defaults) = try testDefaults()
        defer { defaults.removePersistentDomain(forName: name) }

        let session = WorkbenchSession(directory: root, defaults: defaults)
        session.initialize(windowID: "save-as")
        await session.openProject(file)
        XCTAssertEqual(session.media.sourceURL?.lastPathComponent, "motion.mp4")
        session.addCue(start: 0.1, end: 0.6, text: "draft")
        let existing = targetDirectory.appending(path: "new.aeginext")
        try Data("fixture".utf8).write(to: existing)
        do {
            try await session.saveCopy(in: targetDirectory, named: "new", overwrite: false)
            XCTFail("Save As replaced an existing file without confirmation")
        } catch {
            XCTAssertEqual(try Data(contentsOf: existing), Data("fixture".utf8))
            XCTAssertEqual(session.projectURL?.lastPathComponent, "first.aeginext")
            XCTAssertTrue(session.containsUnsavedWork)
        }

        try await session.saveCopy(in: targetDirectory, named: "new", overwrite: true)
        XCTAssertEqual(session.projectURL?.lastPathComponent, "new.aeginext")
        let moved = try EngineSession().open(Data(contentsOf: existing))
        XCTAssertEqual(moved.media?.externalPath, media.path)
        XCTAssertEqual(moved.tracks.flatMap(\.cues).first?.text, "draft")
        XCTAssertFalse(session.containsUnsavedWork)
        XCTAssertTrue(FileManager.default.fileExists(atPath: media.path))
    }

    func testSpecifiedMissingStreamKeepsOldMedia() async throws {
        let source = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let session = MediaSession()
        defer { session.close() }
        try await session.open(url: source)
        let item = session.player.currentItem
        do {
            _ = try await session.prepareOpen(url: source, videoIndex: 999, audioIndex: nil, useProjectSelection: true)
            XCTFail("An absent video stream must not be substituted")
        } catch let error as MediaError {
            guard case .missingStream(_, 999) = error else { return XCTFail("Unexpected error: \\(error)") }
            XCTAssertTrue(item === session.player.currentItem)
            XCTAssertEqual(session.sourceURL, source)
        }
    }

    private func testDefaults() throws -> (String, UserDefaults) {
        let name = "AegiNext.tests.\\(UUID())"
        return (name, try XCTUnwrap(UserDefaults(suiteName: name)))
    }

    private func makeWorkspace() throws -> URL {
        let directory = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return directory
    }
}
