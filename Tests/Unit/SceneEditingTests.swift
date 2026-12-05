import CoreFoundation
import CoreGraphics
import XCTest
@testable import AegiNextMobile

final class SceneEditingTests: XCTestCase {
    func testGraphicKeysKeepExactTimesAndComponentCurvesThroughSaveAndUndo() throws {
        let session = try EngineSession()
        let state = try session.apply(EngineCommand(kind: "appendTrack", name: "场景"))
        let track = try XCTUnwrap(state.tracks.first?.id)
        let layer = UUID().uuidString.lowercased()
        let start = MediaTimestamp(numerator: 1, denominator: 1)
        let secondKey = MediaTimestamp(numerator: 2_001, denominator: 1_000)
        let moved = MediaTimestamp(numerator: 5, denominator: 2)
        let end = MediaTimestamp(numerator: 3, denominator: 1)
        _ = try session.apply(SceneCommand(kind: "sceneCreateShape", layerId: layer, trackId: track,
                                           start: start, end: end, shape: "ELLIPSE", name: "测试图形"))
        _ = try session.apply(SceneCommand(kind: "sceneProperty", layerId: layer, property: "POSITION", time: start,
                                           values: [0, 0], curves: [SceneCurve(interpolation: .hold), SceneCurve(interpolation: .easeIn)]))
        let withKeys = try session.apply(SceneCommand(kind: "sceneProperty", layerId: layer, property: "POSITION", time: secondKey,
                                                      values: [100, 80]))
        let sceneClip = try XCTUnwrap(withKeys.sceneTracks?.flatMap(\.clips).first { $0.id == layer })
        XCTAssertEqual(sceneClip.keyframes.map(\.time), [start, secondKey])

        let details = try session.query(SceneCommand(kind: "sceneDetails", layerId: layer,
                                                     time: MediaTimestamp(numerator: 3, denominator: 2)), as: SceneDetails.self)
        let position = try XCTUnwrap(details.properties.first { $0.property == "POSITION" })
        XCTAssertEqual(position.keys[0].curves.map(\.interpolation), [.hold, .easeIn])
        XCTAssertEqual(position.values[0], 0, accuracy: 0.001)
        XCTAssertEqual(position.values[1], 20, accuracy: 0.1)

        let movedState = try session.apply(SceneCommand(kind: "sceneMoveKey", layerId: layer, property: "POSITION", time: secondKey, newTime: moved))
        XCTAssertEqual(movedState.sceneTracks?.flatMap(\.clips).first { $0.id == layer }?.keyframes.last?.time, moved)
        let undone = try session.apply(EngineCommand(kind: "undo"))
        XCTAssertEqual(undone.sceneTracks?.flatMap(\.clips).first { $0.id == layer }?.keyframes.last?.time, secondKey)
        let reopened = try EngineSession().open(session.save())
        XCTAssertEqual(reopened.sceneTracks?.flatMap(\.clips).first { $0.id == layer }?.keyframes.map(\.time), [start, secondKey])

        let applied = try session.apply(EngineCommand(kind: "applyEffect", layerId: layer, presetId: "builtin:fade-in"))
        let instance = try XCTUnwrap(applied.sceneTracks?.flatMap(\.clips).first { $0.id == layer }?.effects?.first)
        let updated = try session.apply(EngineCommand(kind: "updateEffect", layerId: layer, effectId: instance.id, isEnabled: false))
        XCTAssertEqual(updated.sceneTracks?.flatMap(\.clips).first { $0.id == layer }?.effects?.first?.isEnabled, false)
    }

    func testMaskTopologyCanBeUnlockedAndRoundTripped() throws {
        let session = try EngineSession()
        let start = MediaTimestamp(numerator: 1, denominator: 1)
        let end = MediaTimestamp(numerator: 3, denominator: 1)
        let initial = try session.apply(EngineCommand(kind: "appendCue", text: "你好😀かな", start: start, end: end))
        let cue = try XCTUnwrap(initial.tracks.flatMap(\.cues).first)
        let points = [ScenePointValue(x: 50, y: 50), ScenePointValue(x: 250, y: 50),
                      ScenePointValue(x: 250, y: 250), ScenePointValue(x: 50, y: 250)]
        _ = try session.apply(SceneCommand(kind: "sceneCreateMask", layerId: cue.layerId, shape: "VECTOR", points: points))
        let request = SceneCommand(kind: "sceneDetails", layerId: cue.layerId, time: start)
        let first = try session.query(request, as: SceneDetails.self)
        let contour = try XCTUnwrap(first.mask?.contours.first)
        let node = try XCTUnwrap(contour.nodes.first)
        _ = try session.apply(SceneCommand(kind: "sceneProperty", layerId: cue.layerId, nodeId: node.id,
                                           property: "MASK_NODE_POSITION", time: start, values: [60, 60]))
        XCTAssertEqual(try session.query(request, as: SceneDetails.self).mask?.topologyLocked, true)
        XCTAssertThrowsError(try session.apply(SceneCommand(kind: "sceneSplitSegment", layerId: cue.layerId,
                                                            nodeId: node.id, contourId: contour.id)))
        _ = try session.apply(SceneCommand(kind: "sceneClearMaskKeys", layerId: cue.layerId))
        _ = try session.apply(SceneCommand(kind: "sceneSplitSegment", layerId: cue.layerId, nodeId: node.id, contourId: contour.id))
        _ = try session.apply(SceneCommand(kind: "sceneInvertMask", layerId: cue.layerId, inverted: true))
        let range = UUID().uuidString.lowercased()
        _ = try session.apply(SceneCommand(kind: "sceneSetRange", subtitleId: cue.id, rangeId: range, startIndex: 2, length: 2))
        _ = try session.apply(SceneCommand(kind: "sceneProperty", layerId: cue.layerId, rangeId: range,
                                           state: "ACTIVE", property: "FILL", time: start, values: [1, 0, 0, 1]))

        let restored = try EngineSession()
        _ = try restored.open(session.save())
        let result = try restored.query(SceneCommand(kind: "sceneDetails", layerId: cue.layerId, rangeId: range,
                                                      state: "ACTIVE", time: start), as: SceneDetails.self)
        XCTAssertEqual(result.mask?.contours.first?.nodes.count, 5)
        XCTAssertEqual(result.mask?.inverted, true)
        XCTAssertEqual(result.ranges.first?.text, "😀")
        XCTAssertEqual(result.properties.first { $0.property == "FILL" }?.keys.first?.values, [1, 0, 0, 1])
    }

    func testSharedRendererHitsActualEllipseAndDrawsItsCenter() throws {
        let session = try EngineSession()
        guard session.hasSharedRenderer else { return }
        let state = try session.apply(EngineCommand(kind: "appendTrack", name: "场景"))
        let layer = UUID().uuidString.lowercased()
        let time = MediaTimestamp(numerator: 2, denominator: 1)
        _ = try session.apply(SceneCommand(kind: "sceneCreateShape", layerId: layer,
                                           start: MediaTimestamp(numerator: 1, denominator: 1),
                                           end: MediaTimestamp(numerator: 3, denominator: 1), shape: "ELLIPSE", name: "椭圆"))
        let center = ScenePointValue(x: Double(state.width) / 2, y: Double(state.height) / 2)
        let hit = try session.query(SceneCommand(kind: "sceneGeometry", time: time, point: center), as: SceneGeometry.self)
        XCTAssertEqual(hit.hitLayerId, layer)
        XCTAssertFalse(hit.outline.isEmpty)
        let corner = try session.query(SceneCommand(kind: "sceneGeometry", time: time, point: .init(x: 0, y: 0)), as: SceneGeometry.self)
        XCTAssertNil(corner.hitLayerId)

        let image = try XCTUnwrap(session.render(seconds: time.seconds, width: state.width, height: state.height,
                                                 projectDirectory: nil, trackID: nil))
        let bytes = try XCTUnwrap(image.dataProvider?.data)
        let address = try XCTUnwrap(CFDataGetBytePtr(bytes))
        let centerIndex = (state.height / 2) * image.bytesPerRow + (state.width / 2) * 4 + 3
        XCTAssertGreaterThan(address[centerIndex], 0)
        XCTAssertEqual(address[3], 0)
    }
}
