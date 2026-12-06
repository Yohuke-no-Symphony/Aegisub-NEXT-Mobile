import CoreFoundation
import CoreGraphics
import Foundation
import XCTest
@testable import AegiNextMobile

final class LegacyProjectTests: XCTestCase {
    func testVersionThreeSubtitleSurvivesEditingRenderingAndExport() throws {
        // This fixture comes from the upstream v3 downgrade helper, including
        // its legacy subtitleTracks, uniform margin and scalar opacity keys.
        let fixture = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "LegacyProjectV3", withExtension: "aeginext"))
        let bytes = try Data(contentsOf: fixture)
        let legacy = try XCTUnwrap(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
        XCTAssertEqual(legacy["version"] as? Int, 3)
        XCTAssertNotNil(legacy["subtitleTracks"])
        XCTAssertNil(legacy["tracks"])

        let session = try EngineSession()
        let freshDocument = try XCTUnwrap(JSONSerialization.jsonObject(with: session.save()) as? [String: Any])
        let currentVersion = try XCTUnwrap(freshDocument["version"] as? Int)
        XCTAssertGreaterThan(currentVersion, 3)
        let opened = try session.open(bytes)
        let track = try XCTUnwrap(opened.tracks.first)
        let cue = try XCTUnwrap(track.cues.first)
        let start = MediaTimestamp(numerator: 1, denominator: 24)
        XCTAssertEqual(opened.name, "Legacy subtitle")
        XCTAssertEqual(cue.text, "legacy")
        XCTAssertEqual(cue.start, start)
        XCTAssertEqual(cue.end, MediaTimestamp(numerator: 2, denominator: 1))

        let editedText = "旧工程 / 編集済み"
        _ = try session.apply(EngineCommand(kind: "replaceText", id: cue.id, text: editedText))
        let saved = try session.save()
        let metadata = try XCTUnwrap(JSONSerialization.jsonObject(with: saved) as? [String: Any])
        XCTAssertEqual(metadata["version"] as? Int, currentVersion)
        XCTAssertNotNil(metadata["tracks"])
        XCTAssertNil(metadata["subtitleTracks"])

        let reopened = try EngineSession()
        let roundTrip = try reopened.open(saved)
        let reopenedCue = try XCTUnwrap(roundTrip.tracks.first?.cues.first)
        XCTAssertEqual(reopenedCue.id, cue.id)
        XCTAssertEqual(reopenedCue.start, start)
        XCTAssertEqual(reopenedCue.text, editedText)

        let frame = try reopened.frame(seconds: 1)
        let frameCue = try XCTUnwrap(frame.cues.first)
        XCTAssertEqual(frameCue.text, editedText)
        XCTAssertEqual(try XCTUnwrap(frameCue.opacity), 0.5, accuracy: 0.001)

        if reopened.hasSharedRenderer {
            let overlay = try XCTUnwrap(reopened.render(seconds: 1, width: roundTrip.width, height: roundTrip.height,
                                                       projectDirectory: nil, trackID: track.id))
            let pixels = try XCTUnwrap(overlay.dataProvider?.data)
            let address = try XCTUnwrap(CFDataGetBytePtr(pixels))
            XCTAssertTrue(stride(from: 3, to: CFDataGetLength(pixels), by: 4).contains { address[$0] != 0 })
        }

        let output = try reopened.request(EngineCommand(kind: "exportAss", trackId: track.id))
        let ass = String(decoding: output, as: UTF8.self)
        XCTAssertTrue(ass.contains("Dialogue:"))
        XCTAssertTrue(ass.contains(editedText))
    }
}
