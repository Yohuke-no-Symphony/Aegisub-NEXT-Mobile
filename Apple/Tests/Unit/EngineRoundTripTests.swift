import XCTest
@testable import AegiNextMobile

final class EngineRoundTripTests: XCTestCase {
    func testNativeProjectUndoInlineStyleAndASSRoundTrip() throws {
        let session = try EngineSession()
        let initial = try session.apply(EngineCommand(kind: "appendTrack", name: "双语 / 日文"))
        let track = try XCTUnwrap(initial.tracks.last)
        let start = MediaTimestamp(numerator: 1, denominator: 24)
        let end = MediaTimestamp(numerator: 95, denominator: 24)
        let original = "字幕 🧑‍🎨 テスト"
        let next = try session.apply(EngineCommand(kind: "appendCue", trackId: track.id, text: original, start: start, end: end))
        let cue = try XCTUnwrap(next.tracks.last?.cues.first)
        XCTAssertTrue(next.canUndo)

        let emoji = (original as NSString).range(of: "🧑‍🎨")
        let styled = try session.apply(EngineCommand(kind: "applyInlineStyle", id: cue.id,
                                                      style: SubtitleAppearance(bold: true),
                                                      startIndex: emoji.location, length: emoji.length))
        XCTAssertEqual(styled.tracks.last?.cues.first?.inlineStyles?.first?.length, emoji.length)
        let removed = try session.apply(EngineCommand(kind: "undo"))
        XCTAssertTrue(removed.tracks.last?.cues.first?.inlineStyles?.isEmpty ?? true)
        let restored = try session.apply(EngineCommand(kind: "redo"))
        XCTAssertEqual(restored.tracks.last?.cues.first?.text, original)

        let bytes = try session.save()
        let reopened = try EngineSession().open(bytes)
        XCTAssertEqual(reopened.tracks.last?.cues.first?.start, start)
        XCTAssertEqual(reopened.tracks.last?.cues.first?.end, end)
        XCTAssertEqual(reopened.tracks.last?.cues.first?.text, original)
        let ass = String(decoding: try session.request(EngineCommand(kind: "exportAss")), as: UTF8.self)
        XCTAssertTrue(ass.contains("Dialogue:"))
        XCTAssertTrue(ass.contains("テスト"))
    }

    func testInvalidProjectDoesNotDiscardCurrentSession() throws {
        let session = try EngineSession()
        let initial = try session.apply(EngineCommand(kind: "appendTrack", name: "保留"))
        XCTAssertThrowsError(try session.open(Data("{\"version\":20,\"version\":20}".utf8)))
        let bytes = try session.save()
        let restored = try EngineSession().open(bytes)
        XCTAssertEqual(restored.tracks.map(\.id), initial.tracks.map(\.id))
    }

    func testVersionNineteenCanBeEditedAndSavedAsCurrentVersion() throws {
        let original = try EngineSession()
        let initial = try original.apply(EngineCommand(kind: "appendTrack", name: "旧工程"))
        let track = try XCTUnwrap(initial.tracks.last)
        _ = try original.apply(EngineCommand(kind: "appendCue", trackId: track.id, text: "校对",
                                              start: MediaTimestamp(seconds: 1), end: MediaTimestamp(seconds: 2)))
        var legacy = try XCTUnwrap(JSONSerialization.jsonObject(with: original.save()) as? [String: Any])
        let currentVersion = try XCTUnwrap(legacy["version"] as? Int)
        XCTAssertGreaterThan(currentVersion, 19)
        legacy["version"] = 19
        let editor = try EngineSession()
        let opened = try editor.open(JSONSerialization.data(withJSONObject: legacy))
        let cue = try XCTUnwrap(opened.tracks.last?.cues.first)
        XCTAssertEqual(cue.text, "校对")
        _ = try editor.apply(EngineCommand(kind: "replaceText", id: cue.id, text: "已校对"))
        let saved = try editor.save()
        let output = try XCTUnwrap(JSONSerialization.jsonObject(with: saved) as? [String: Any])
        XCTAssertEqual(output["version"] as? Int, currentVersion)
        XCTAssertEqual(try EngineSession().open(saved).tracks.last?.cues.first?.text, "已校对")
    }
}
