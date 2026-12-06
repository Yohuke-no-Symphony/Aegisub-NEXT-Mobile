import CoreFoundation
import CoreGraphics
import XCTest
@testable import AegiNextMobile

final class SharedRendererTests: XCTestCase {
    func testSharedOverlayUsesProjectCanvasAndSelectedTrackWhenAvailable() throws {
        let session = try EngineSession()
        let initial = try session.apply(EngineCommand(kind: "appendTrack", name: "Second track"))
        let first = try XCTUnwrap(initial.tracks.first)
        let second = try XCTUnwrap(initial.tracks.last)
        let start = MediaTimestamp(numerator: 1, denominator: 1)
        let end = MediaTimestamp(numerator: 3, denominator: 1)
        _ = try session.apply(EngineCommand(kind: "appendCue", trackId: first.id,
                                           text: "字幕テスト", start: start, end: end))

        let result = try session.render(seconds: 2, width: initial.width, height: initial.height,
                                        projectDirectory: nil, trackID: first.id)
        guard session.hasSharedRenderer else {
            XCTAssertNil(result)
            return
        }

        let image = try XCTUnwrap(result)
        XCTAssertEqual(image.width, initial.width)
        XCTAssertEqual(image.height, initial.height)
        XCTAssertEqual(image.bytesPerRow, initial.width * 4)
        XCTAssertTrue(try containsVisibleAlpha(image))

        let emptyTrack = try XCTUnwrap(session.render(seconds: 2, width: initial.width, height: initial.height,
                                                     projectDirectory: nil, trackID: second.id))
        XCTAssertFalse(try containsVisibleAlpha(emptyTrack))
        let after = try XCTUnwrap(session.render(seconds: 3, width: initial.width, height: initial.height,
                                                projectDirectory: nil, trackID: first.id))
        XCTAssertFalse(try containsVisibleAlpha(after))
    }

    private func containsVisibleAlpha(_ image: CGImage) throws -> Bool {
        let bytes = try XCTUnwrap(image.dataProvider?.data)
        let address = try XCTUnwrap(CFDataGetBytePtr(bytes))
        let length = CFDataGetLength(bytes)
        return stride(from: 3, to: length, by: 4).contains { address[$0] != 0 }
    }
}
