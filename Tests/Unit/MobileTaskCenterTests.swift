import XCTest
@testable import AegiNextMobile

@MainActor
final class MobileTaskCenterTests: XCTestCase {
    func testDeduplicatesResourceAndKeepsOutputAfterReopeningCenter() async throws {
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        defer { try? FileManager.default.removeItem(at: folder) }
        let center = MobileTaskCenter(directory: folder, permitsBackgroundProcessing: false)
        let task = center.submit(kind: .videoExport, resource: "document", title: "Test") { target, progress in
            progress(0.5)
            let output = target.appending(path: "video.mp4")
            try Data("test payload".utf8).write(to: output)
            return output
        }
        let duplicate = center.submit(kind: .videoExport, resource: "document", title: "Duplicate") { _, _ in
            XCTFail("The same document acquired two active export jobs")
            return nil
        }
        XCTAssertEqual(duplicate, task)
        try await waitForTerminalTask(center, id: task)
        let resumed = MobileTaskCenter(directory: folder, permitsBackgroundProcessing: false)
        XCTAssertEqual(resumed.entry(task)?.state, .completed)
        let output = try XCTUnwrap(resumed.output(for: task))
        XCTAssertEqual(try Data(contentsOf: output), Data("test payload".utf8))
        resumed.remove(task)
        XCTAssertFalse(FileManager.default.fileExists(atPath: output.path))
    }

    func testCancellationRemovesPartialFileAndReleasesQueue() async throws {
        let folder = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        defer { try? FileManager.default.removeItem(at: folder) }
        let center = MobileTaskCenter(directory: folder, permitsBackgroundProcessing: false)
        let first = center.submit(kind: .videoExport, resource: "first", title: "First") { target, progress in
            try Data("partial".utf8).write(to: target.appending(path: ".partial.mp4"))
            progress(0.25)
            try await Task.sleep(for: .seconds(30))
            return nil
        }
        let next = center.submit(kind: .videoExport, resource: "next", title: "Next") { _, _ in nil }
        XCTAssertEqual(center.entry(next)?.state, .queued)
        for _ in 0..<100 {
            if center.entry(first)?.progress == 0.25 { break }
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTAssertEqual(center.entry(first)?.progress, 0.25)
        center.cancel(first)
        try await waitForTerminalTask(center, id: next)
        XCTAssertEqual(center.entry(first)?.state, .cancelled)
        XCTAssertFalse(FileManager.default.fileExists(atPath: folder.appending(path: first.uuidString).path))
        XCTAssertEqual(center.entry(next)?.state, .completed)
    }

    private func waitForTerminalTask(_ center: MobileTaskCenter, id: UUID) async throws {
        for _ in 0..<200 {
            if center.entry(id)?.state.isActive == false { return }
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTFail("Task stayed active")
    }
}
