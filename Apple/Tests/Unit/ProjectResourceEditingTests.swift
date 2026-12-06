import UIKit
import XCTest
import CryptoKit
@testable import AegiNextMobile

@MainActor
final class ProjectResourceEditingTests: XCTestCase {
    func testImageImportPlacementUndoAndManagedRelocation() async throws {
        let root = try workspace()
        defer { try? FileManager.default.removeItem(at: root) }
        let defaults = try XCTUnwrap(UserDefaults(suiteName: root.lastPathComponent))
        defer { defaults.removePersistentDomain(forName: root.lastPathComponent) }
        let session = WorkbenchSession(directory: root, defaults: defaults)
        session.initialize(windowID: "images")
        let source = root.appending(path: "subtitle.png")
        try image(.blue).write(to: source)
        let duplicate = root.appending(path: "subtitle-copy.png")
        try FileManager.default.copyItem(at: source, to: duplicate)
        try await session.importImages([source, duplicate], folder: nil, copy: true)
        let library = try XCTUnwrap(session.snapshot?.assetLibrary)
        XCTAssertEqual(library.items.count, 2)
        XCTAssertEqual(library.images.count, 1)
        let item = try XCTUnwrap(library.items.first)
        session.seek(2)
        session.placeImage(item)
        XCTAssertEqual(session.selectedSceneClip?.start.seconds, 2)
        XCTAssertEqual(session.snapshot?.assetLibrary?.images.first?.uses, 1)
        XCTAssertThrowsError(try session.engine().apply(AssetLibraryCommand(action: "removeItem", id: item.id)))
        session.undo()
        XCTAssertEqual(session.snapshot?.assetLibrary?.images.first?.uses, 0)
        session.redo()
        let target = root.appending(path: "deliver", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: target, withIntermediateDirectories: true)
        try await session.saveCopy(in: target, named: "managed", overwrite: false)
        let accepted = try XCTUnwrap(session.snapshot?.assetLibrary?.images.first)
        let url = try XCTUnwrap(accepted.url(in: target))
        XCTAssertEqual(try Data(contentsOf: url), try Data(contentsOf: source))
        let reopened = try EngineSession().open(Data(contentsOf: target.appending(path: "managed.aeginext")))
        XCTAssertEqual(reopened.assetLibrary?.images.first?.uses, 1)
        let core = try session.engine()
        let preview = try XCTUnwrap(core.render(seconds: 3, width: reopened.width, height: reopened.height, projectDirectory: target.path))
        let pixels = try XCTUnwrap(preview.dataProvider?.data)
        let center = (preview.height / 2) * preview.bytesPerRow + (preview.width / 2) * 4
        XCTAssertGreaterThan(try XCTUnwrap(CFDataGetBytePtr(pixels))[center + 3], 0)
        let export = root.appending(path: "frozen", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: export, withIntermediateDirectories: true)
        let freeze = ["kind": "freezeExport", "projectDirectory": target.path, "target": export.path]
        let frozen = try EngineSession()
        let result = try frozen.open(core.queryData(freeze))
        let exported = try XCTUnwrap(frozen.render(seconds: 3, width: result.width, height: result.height, projectDirectory: export.path))
        XCTAssertEqual(try XCTUnwrap(exported.dataProvider?.data) as Data, pixels as Data)
    }

    func testExternalLinkRequiresOriginalBytesAndRemainsUndoable() async throws {
        let root = try workspace()
        defer { try? FileManager.default.removeItem(at: root) }
        let defaults = try XCTUnwrap(UserDefaults(suiteName: root.lastPathComponent))
        defer { defaults.removePersistentDomain(forName: root.lastPathComponent) }
        let session = WorkbenchSession(directory: root, defaults: defaults)
        session.initialize(windowID: "linked")
        try await session.saveCopy(in: root, named: "linked", overwrite: false)
        let original = root.appending(path: "clapper.png")
        try image(.red).write(to: original)
        try await session.importImages([original], folder: nil, copy: false)
        let asset = try XCTUnwrap(session.snapshot?.assetLibrary?.images.first)
        XCTAssertTrue(asset.linked)
        let moved = root.appending(path: "moved.png")
        try FileManager.default.moveItem(at: original, to: moved)
        let wrong = root.appending(path: "unrelated.png")
        try image(.black).write(to: wrong)
        do { try await session.relinkImage(asset.id, to: wrong); XCTFail("Expected content mismatch") } catch {}
        XCTAssertEqual(session.snapshot?.assetLibrary?.images.first?.relativePath, "clapper.png")
        try await session.relinkImage(asset.id, to: moved)
        XCTAssertEqual(session.snapshot?.assetLibrary?.images.first?.id, asset.id)
        XCTAssertEqual(session.snapshot?.assetLibrary?.images.first?.relativePath, "moved.png")
        session.undo()
        XCTAssertEqual(session.snapshot?.assetLibrary?.images.first?.relativePath, "clapper.png")
    }

    func testMergeMultipleSourcesRejectsDuplicateAndRollsBackTheBatch() async throws {
        let root = try workspace()
        defer { try? FileManager.default.removeItem(at: root) }
        let defaults = try XCTUnwrap(UserDefaults(suiteName: root.lastPathComponent))
        defer { defaults.removePersistentDomain(forName: root.lastPathComponent) }
        let session = WorkbenchSession(directory: root, defaults: defaults)
        session.initialize(windowID: "merge")
        let first = root.appending(path: "first.aeginext")
        let second = root.appending(path: "second.aeginext")
        for url in [first, second] {
            let core = try EngineSession()
            let track = try XCTUnwrap(core.state(library: session.libraryDirectory).tracks.first)
            _ = try core.apply(EngineCommand(kind: "appendCue", trackId: track.id, text: url.lastPathComponent,
                                             start: .init(seconds: 1), end: .init(seconds: 3)))
            try core.save().write(to: url)
        }
        let contributor = WorkbenchSession(directory: root, defaults: defaults)
        contributor.initialize(windowID: "source")
        await contributor.openProject(second)
        let png = root.appending(path: "overlay.png")
        try image(.green).write(to: png)
        XCTAssertTrue(contributor.performSceneRequest(AssetLibraryCommand(action: "addFolder", name: "Plate")))
        let folder = try XCTUnwrap(contributor.snapshot?.assetLibrary?.folders.first)
        try await contributor.importImages([png], folder: folder.id, copy: true)
        let picture = try XCTUnwrap(contributor.snapshot?.assetLibrary?.items.first)
        contributor.seek(1)
        contributor.placeImage(picture)
        try await contributor.saveToOriginal()
        let resource = try XCTUnwrap(contributor.snapshot?.assetLibrary?.images.first?.url(in: root))
        let acceptedImage = try Data(contentsOf: resource)
        let before = try session.bytes()
        do { try await session.mergeProjects([first, first], folderGrants: []); XCTFail("Expected duplicate rejection") } catch {}
        XCTAssertEqual(try session.bytes(), before)
        do { try await session.mergeProjects([first, root.appending(path: "missing.aeginext")], folderGrants: []); XCTFail("Expected read failure") } catch {}
        XCTAssertEqual(try session.bytes(), before)
        try FileManager.default.removeItem(at: resource)
        do { try await session.mergeProjects([first, second], folderGrants: [root]); XCTFail("Expected missing resource rejection") } catch {}
        XCTAssertEqual(try session.bytes(), before)
        try acceptedImage.write(to: resource)
        try await session.mergeProjects([first, second], folderGrants: [])
        XCTAssertEqual(Set(session.snapshot?.tracks.flatMap(\.cues).map(\.text) ?? []), ["first.aeginext", "second.aeginext"])
        let merged = try XCTUnwrap(session.snapshot?.assetLibrary)
        XCTAssertEqual(merged.images.first?.uses, 1)
        XCTAssertNotEqual(merged.items.first?.id, picture.id)
        XCTAssertNotEqual(merged.folders.first?.id, folder.id)
        let mergedImage = try XCTUnwrap(merged.images.first?.url(in: session.projectDirectoryURL))
        XCTAssertEqual(try Data(contentsOf: mergedImage), acceptedImage)
        let projectAttachment = XCTAttachment(data: try session.bytes(), uniformTypeIdentifier: "public.json")
        projectAttachment.name = "merged.aeginext"
        projectAttachment.lifetime = .keepAlways
        add(projectAttachment)
        let imageAttachment = XCTAttachment(data: acceptedImage, uniformTypeIdentifier: "public.png")
        imageAttachment.name = mergedImage.lastPathComponent
        imageAttachment.lifetime = .keepAlways
        add(imageAttachment)
        session.undo()
        XCTAssertEqual(try session.bytes(), before)
    }

    func testPreparedMergeRejectsChangedTargetAndCannotBeReused() throws {
        let root = try workspace()
        defer { try? FileManager.default.removeItem(at: root) }
        let target = try EngineSession()
        let scratch = try EngineSession()
        _ = try scratch.open(target.save())
        let source = root.appending(path: "source.aeginext")
        try EngineSession().save().write(to: source)
        _ = try scratch.query(ResourceEditRequest(kind: "prepareProjectMerge", files: [source.path], projectDirectory: root.path), as: PreparedResourceResult.self)
        _ = try target.apply(EngineCommand(kind: "appendTrack", name: "other edit"))
        let expected = try target.save()
        XCTAssertThrowsError(try target.commitResources(from: scratch))
        XCTAssertThrowsError(try target.commitResources(from: scratch))
        XCTAssertEqual(try target.save(), expected)
    }

    private func workspace() throws -> URL {
        let directory = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return directory
    }

    private func image(_ color: UIColor) -> Data {
        let data = UIGraphicsImageRenderer(size: .init(width: 7, height: 4)).pngData { context in
            color.setFill()
            context.fill(CGRect(x: 0, y: 0, width: 7, height: 4))
        }
        let hash = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        let cache = URL.temporaryDirectory.appending(path: "AegiNext/image-content/" + hash)
        if !FileManager.default.fileExists(atPath: cache.path) {
            addTeardownBlock {
                if FileManager.default.fileExists(atPath: cache.path) { try FileManager.default.removeItem(at: cache) }
            }
        }
        return data
    }
}
