import XCTest
@testable import AegiNextMobile

final class SubtitleImportAndTransformTests: XCTestCase {
    func testEnhancedLrcImportsWordTimingAndExportsFourFormatsAtPlaybackOrigin() throws {
        let engine = try EngineSession()
        let media = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        _ = try engine.apply(EngineCommand(kind: "bindMedia", path: media.path))
        var project = try XCTUnwrap(JSONSerialization.jsonObject(with: engine.save()) as? [String: Any])
        var binding = try XCTUnwrap(project["media"] as? [String: Any])
        binding["mediaOrigin"] = ["numerator": 5, "denominator": 2]
        binding["playbackOrigin"] = ["numerator": 1, "denominator": 1]
        project["media"] = binding
        _ = try engine.open(JSONSerialization.data(withJSONObject: project))

        let source = try engine.save()
        let text = "\u{FEFF}[ti:Test]\n[00:02.00]<00:02.00>Hello <00:02.50>world<00:03.00>\n"
        let review = try prepare(text, format: "lrc", in: engine)
        XCTAssertTrue(review.diagnostics.contains { $0.code == "Lrc.Metadata" })
        XCTAssertEqual(review.samples.first?.start, MediaTimestamp(numerator: 1, denominator: 2))
        let state = try engine.apply(commitRequest(review, from: engine))
        let track = try XCTUnwrap(state.tracks.first { !$0.cues.isEmpty })
        let expected: [(SubtitleExportFormat, String)] = [
            (.ass, "0:00:02.00"), (.srt, "00:00:02,000 --> 00:00:03,000"),
            (.lrc, "[00:02.00]Hello world"), (.enhancedLrc, "[00:02.00]<00:02.00>Hello <00:02.50>world<00:03.00>")
        ]
        let before = try engine.save()
        for (format, content) in expected {
            let result = try engine.query(SubtitleExportRequest(format: format, trackId: track.id), as: SubtitleExportReview.self)
            XCTAssertTrue(result.text.contains(content), result.text)
            XCTAssertEqual(result.diagnostics.contains { $0.code == "Lrc.Karaoke" }, format == .lrc)
            XCTAssertFalse(result.diagnostics.contains { $0.code == "Subtitle.PlaybackOriginUnknown" })
        }
        XCTAssertEqual(try engine.save(), before)
        _ = try engine.apply(EngineCommand(kind: "undo"))
        XCTAssertEqual(try engine.save(), source)
    }

    func testLrcHandlesRepeatedTagsOffsetAndUnknownPlaybackOrigin() throws {
        let engine = try EngineSession()
        let media = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        _ = try engine.apply(EngineCommand(kind: "bindMedia", path: media.path))
        let review = try prepare("[offset:250]\n[00:01.00][00:03.00]Repeated\n[00:04.00]", format: "lrc", in: engine)
        XCTAssertEqual(review.samples.map(\.start), [MediaTimestamp(numerator: 3, denominator: 4),
                                                   MediaTimestamp(numerator: 11, denominator: 4)])
        XCTAssertTrue(review.diagnostics.contains { $0.code == "Subtitle.PlaybackOriginUnknown" })
        _ = try engine.apply(commitRequest(review, from: engine))
        for format in SubtitleExportFormat.allCases {
            let result = try engine.query(SubtitleExportRequest(format: format), as: SubtitleExportReview.self)
            XCTAssertTrue(result.diagnostics.contains { $0.code == "Subtitle.PlaybackOriginUnknown" })
        }
    }

    func testSrtReviewPartitionsOverlapsAndCommitsOneUndo() throws {
        let engine = try EngineSession()
        let source = try engine.save()
        let text = "\u{FEFF}" + """
        1
        00:00:00,125 --> 00:00:03,000
        中文 😀

        2
        00:00:00,500 --> 00:00:01,000
        日本語
        """
        let details = try prepare(text, format: "srt", in: engine)
        XCTAssertEqual(details.subtitleCount, 2)
        XCTAssertEqual(details.tracks.count, 2)
        XCTAssertEqual(details.samples.first?.start, MediaTimestamp(numerator: 1, denominator: 8))
        XCTAssertEqual(details.samples.first?.text, "中文 😀")
        XCTAssertEqual(try engine.save(), source)

        let state = try engine.apply(commitRequest(details, from: engine))
        XCTAssertEqual(state.tracks.flatMap(\.cues).count, 2)
        _ = try engine.apply(EngineCommand(kind: "undo"))
        XCTAssertEqual(try engine.save(), source)
    }

    func testInvalidSubtitleAndStaleReviewLeaveTargetIntact() throws {
        let engine = try EngineSession()
        let source = try engine.save()
        XCTAssertThrowsError(try prepare("1\n00:00:01,000 --> 00:00:00,100\n无效", format: "srt", in: engine))
        XCTAssertEqual(try engine.save(), source)

        let text = "1\n00:00:01,000 --> 00:00:03,000\n要导入的字幕"
        let details = try prepare(text, format: "srt", in: engine)
        let command = try commitRequest(details, from: engine)
        _ = try engine.apply(EngineCommand(kind: "appendTrack", name: "另一个编辑"))
        let changed = try engine.save()
        XCTAssertThrowsError(try engine.apply(command))
        XCTAssertEqual(try engine.save(), changed)
    }

    func testOrderedAssTransformsRetainColorSpaceAndExactIntervals() throws {
        let text = #"""
        [Script Info]
        ScriptType: v4.00+
        PlayResX: 640
        PlayResY: 360
        LayoutResX: 640
        LayoutResY: 360
        WrapStyle: 1
        [V4+ Styles]
        Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, ScaleX, ScaleY, Spacing, Outline, Shadow, Alignment
        Style: Default,Noto Sans,20,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,100,100,2,2,2,2
        [Events]
        Format: Layer, Start, End, Style, Text
        Dialogue: 0,0:00:10.00,0:00:12.00,Default,{\1c&H000000&\1a&H00&\t(\1c&HFFFFFF&)\t(1000,2000,\1a&HFF&)}字幕
        """#
        let engine = try EngineSession()
        let details = try prepare(text, format: "ass", in: engine)
        _ = try engine.apply(commitRequest(details, from: engine))
        let layer = details.firstLayerId
        let original = try color(in: engine, layer: layer)
        let operations = try XCTUnwrap(original.operations)
        XCTAssertEqual(original.colorSpace, "SRGB")
        XCTAssertEqual(operations.map(\.componentMask), [7, 8])
        let before = try engine.save()

        let instant = MediaTimestamp(numerator: 34, denominator: 3)
        var update = SceneTransformCommand(kind: "sceneUpdateTransform", layerID: layer,
                                           target: original, operationID: operations[0].id)
        update.start = instant
        update.end = instant
        _ = try engine.apply(update)
        var move = SceneTransformCommand(kind: "sceneMoveTransform", layerID: layer,
                                         target: original, operationID: operations[0].id)
        move.index = 1
        _ = try engine.apply(move)

        let reopened = try EngineSession()
        _ = try reopened.open(engine.save())
        let restored = try color(in: reopened, layer: layer)
        XCTAssertEqual(restored.colorSpace, "SRGB")
        XCTAssertEqual(restored.operations?.map(\.id), [operations[1].id, operations[0].id])
        XCTAssertEqual(restored.operations?.last?.start, instant)
        XCTAssertEqual(restored.operations?.last?.end, instant)
        XCTAssertEqual(restored.operations?.last?.componentMask, 7)
        XCTAssertEqual(restored.operations?.last?.values, operations[0].values)

        _ = try engine.apply(EngineCommand(kind: "undo"))
        _ = try engine.apply(EngineCommand(kind: "undo"))
        XCTAssertEqual(try engine.save(), before)
    }

    func testCreateAndRemoveOrderedTransformAndKeepFractionalTextExact() throws {
        let engine = try EngineSession()
        let start = MediaTimestamp(numerator: 1, denominator: 1)
        let end = MediaTimestamp(numerator: 3, denominator: 1)
        let state = try engine.apply(EngineCommand(kind: "appendCue", text: "测试", start: start, end: end))
        let layer = try XCTUnwrap(state.tracks.first?.cues.first?.layerId)
        let property = try color(in: engine, layer: layer)
        XCTAssertFalse(property.ordered)
        let fraction = MediaTimestamp(numerator: 4, denominator: 3)
        XCTAssertEqual(SceneTransformTime.parse(SceneTransformTime.display(fraction)), fraction)
        XCTAssertEqual(SceneTransformTime.parse("-00:01.25"), MediaTimestamp(numerator: -125, denominator: 100))

        let id = UUID().uuidString.lowercased()
        var change = SceneTransformCommand(kind: "sceneAddTransform", layerID: layer, target: property, operationID: id)
        change.start = start
        change.end = end
        change.values = [1, 1, 1, 0.5]
        change.mode = .multiply
        change.componentMask = 8
        change.curve = SceneCurve(interpolation: .power, exponent: 2, reverse: true)
        _ = try engine.apply(change)
        let new = try color(in: engine, layer: layer)
        XCTAssertEqual(new.operations?.first?.mode, .multiply)
        XCTAssertEqual(new.operations?.first?.curve, change.curve)

        _ = try engine.apply(SceneTransformCommand(kind: "sceneRemoveTransform", layerID: layer,
                                                   target: new, operationID: id))
        XCTAssertFalse(try color(in: engine, layer: layer).ordered)
        _ = try engine.apply(EngineCommand(kind: "undo"))
        XCTAssertEqual(try color(in: engine, layer: layer).operations?.first?.id, id)
    }

    private func prepare(_ text: String, format: String, in engine: EngineSession) throws -> SubtitleImportDetails {
        try engine.query(SubtitleImportRequest(kind: "prepareSubtitleImport", name: "Test", format: format, text: text),
                         as: SubtitleImportDetails.self)
    }

    private func commitRequest(_ details: SubtitleImportDetails, from engine: EngineSession) throws -> SubtitleImportRequest {
        let project = try engine.request(SubtitleImportRequest(kind: "readPreparedSubtitleImport", id: details.id))
        return SubtitleImportRequest(kind: "commitSubtitleImport", fingerprint: details.fingerprint, project: project)
    }

    private func color(in engine: EngineSession, layer: String) throws -> SceneProperty {
        let details = try engine.query(SceneCommand(kind: "sceneDetails", layerId: layer, time: MediaTimestamp(seconds: 1)),
                                       as: SceneDetails.self)
        return try XCTUnwrap(details.properties.first { $0.property == "FILL" })
    }
}
