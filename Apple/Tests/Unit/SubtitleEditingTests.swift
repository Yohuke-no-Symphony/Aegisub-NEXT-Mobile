import XCTest
@testable import AegiNextMobile

final class SubtitleEditingTests: XCTestCase {
    func testDraftAndFormattingUseOneUndoAndPreserveOtherUnicodeSpans() throws {
        let engine = try EngineSession()
        let track = try makeTrack(in: engine)
        let original = "À 🧑‍🎨 日本語"
        let initial = try append(original, on: track, from: 1, to: 4, in: engine)
        let emoji = (original as NSString).range(of: "🧑‍🎨")
        _ = try engine.apply(EngineCommand(kind: "applyInlineStyle", id: initial.id,
                                           style: SubtitleAppearance(bold: true),
                                           startIndex: emoji.location, length: emoji.length))

        let draft = "a\u{0300}追加 🧑‍🎨 日本語"
        let japanese = (draft as NSString).range(of: "日本語")
        var edit = EngineCommand(kind: "editSubtitleSpan", id: initial.id,
                                 style: SubtitleAppearance(fontFamily: "Hiragino Sans", fontSize: 47,
                                                           strikethrough: true, letterSpacing: 2),
                                 startIndex: japanese.location, length: japanese.length)
        edit.draftText = draft
        let styled = try cue(in: engine.apply(edit), on: track)
        XCTAssertEqual(Array(styled.text.utf16), Array(draft.utf16))
        XCTAssertEqual(styled.inlineStyles?.first(where: { $0.style.bold == true })?.startIndex,
                       (draft as NSString).range(of: "🧑‍🎨").location)
        XCTAssertEqual(styled.inlineStyles?.last?.style.fontSize, 47)
        XCTAssertEqual(styled.inlineStyles?.last?.style.fontFamily, "Hiragino Sans")
        XCTAssertEqual(styled.inlineStyles?.last?.style.strikethrough, true)

        let undone = try cue(in: engine.apply(EngineCommand(kind: "undo")), on: track)
        XCTAssertEqual(undone.text, original)
        XCTAssertEqual(undone.inlineStyles?.first?.length, emoji.length)
        XCTAssertEqual(undone.inlineStyles?.count, 1)
    }

    func testKaraokeTimingAndVisualStatesSurviveToggleAndProjectReopen() throws {
        let engine = try EngineSession()
        let track = try makeTrack(in: engine)
        let text = "字🧑‍🎨幕"
        let initial = try append(text, on: track, from: 2, to: 5, in: engine)
        let emoji = (text as NSString).range(of: "🧑‍🎨")
        let range = try cue(in: engine.apply(EngineCommand(kind: "createKaraokeClip", id: initial.id,
                                                          start: MediaTimestamp(numerator: 1, denominator: 7),
                                                          end: MediaTimestamp(seconds: 1),
                                                          startIndex: emoji.location, length: emoji.length)), on: track)
        let clip = try XCTUnwrap(range.karaoke?.first)
        XCTAssertEqual(clip.range, emoji)

        var kind = EngineCommand(kind: "karaokeHighlightKind", id: initial.id, karaokeClipId: clip.id)
        kind.highlightKind = KaraokeHighlightKind.outlineStep.rawValue
        _ = try engine.apply(kind)

        var active = EngineCommand(kind: "editSubtitleSpan", id: initial.id,
                                   style: SubtitleAppearance(colorHex: "#FFA000"),
                                   startIndex: emoji.location, length: emoji.length)
        active.karaokeState = "ACTIVE"
        _ = try engine.apply(active)
        var inactive = active
        inactive.karaokeState = "INACTIVE"
        inactive.style = SubtitleAppearance(colorHex: "#2244AA99")
        _ = try engine.apply(inactive)

        var move = EngineCommand(kind: "updateKaraokeClip", id: initial.id,
                                 end: MediaTimestamp(seconds: 1.2), karaokeClipId: clip.id)
        move.linked = true
        _ = try engine.apply(move)
        _ = try engine.apply(EngineCommand(kind: "updateKaraokeClip", id: initial.id,
                                           time: MediaTimestamp(numerator: 13, denominator: 10), karaokeClipId: clip.id))
        let disabled = try cue(in: engine.apply(EngineCommand(kind: "toggleKaraoke", id: initial.id, isEnabled: false)), on: track)
        XCTAssertEqual(disabled.karaoke?.count, 0)
        XCTAssertEqual(disabled.inactiveKaraoke?.first?.id, clip.id)

        let reopened = try EngineSession()
        _ = try reopened.open(engine.save())
        let restored = try cue(in: reopened.apply(EngineCommand(kind: "toggleKaraoke", id: initial.id, isEnabled: true)), on: track)
        XCTAssertEqual(restored.karaoke?.first?.id, clip.id)
        XCTAssertEqual(restored.karaoke?.first?.start, MediaTimestamp(numerator: 1, denominator: 7))
        XCTAssertEqual(restored.karaoke?.first?.end, MediaTimestamp(numerator: 101, denominator: 70))
        XCTAssertEqual(restored.karaoke?.first?.highlightKind, .outlineStep)
        XCTAssertEqual(restored.karaokeStyleSpans?.first?.active?.colorHex, "#FFA000")
        XCTAssertEqual(restored.karaokeStyleSpans?.first?.inactive?.colorHex, "#2244AA99")
    }

    func testSubtitleSelectionBatchOperationsUseDesktopRules() throws {
        let engine = try EngineSession()
        let track = try makeTrack(in: engine)
        let first = try append("中文", on: track, from: 1, to: 2, in: engine)
        let second = try append("日本語", on: track, from: 2, to: 3, in: engine)
        let tag = SubtitleColorTag.defaults[0]
        var tagging = EngineCommand(kind: "tagSubtitles", name: tag.name)
        tagging.ids = [first.id, second.id]
        tagging.colorTagId = tag.id
        tagging.colorHex = tag.colorHex
        let tagged = try engine.apply(tagging)
        let storedTag = try XCTUnwrap(tagged.colorTags?.first)
        XCTAssertEqual(storedTag.name, tag.name)
        XCTAssertEqual(tagged.tracks.first(where: { $0.id == track })?.cues.compactMap(\.colorTagId),
                       [storedTag.id, storedTag.id])

        var shift = EngineCommand(kind: "shiftSubtitles", time: MediaTimestamp(numerator: -1, denominator: 4))
        shift.ids = [first.id, second.id]
        XCTAssertEqual(try cue(in: engine.apply(shift), on: track).start, MediaTimestamp(numerator: 3, denominator: 4))

        var merge = EngineCommand(kind: "mergeSubtitles")
        merge.ids = [first.id, second.id]
        merge.drafts = [second.id: "日本語を編集"]
        let merged = try cue(in: engine.apply(merge), on: track)
        XCTAssertEqual(merged.text, "中文\n日本語を編集")
        XCTAssertEqual(merged.id, first.id)
        XCTAssertEqual(merged.colorTagId, storedTag.id)
        let undo = try engine.apply(EngineCommand(kind: "undo"))
        XCTAssertEqual(undo.tracks.first(where: { $0.id == track })?.cues.map(\.text), ["中文", "日本語"])
        _ = try engine.apply(EngineCommand(kind: "redo"))

        let split = try engine.apply(EngineCommand(kind: "splitSubtitle", id: merged.id, time: MediaTimestamp(seconds: 1.5)))
        let splitCues = try XCTUnwrap(split.tracks.first(where: { $0.id == track })?.cues)
        XCTAssertEqual(splitCues.count, 2)
        XCTAssertEqual(splitCues.map(\.text), [merged.text, merged.text])
        var delete = EngineCommand(kind: "removeSubtitles")
        delete.ids = splitCues.map(\.id)
        XCTAssertEqual(try engine.apply(delete).tracks.first(where: { $0.id == track })?.cues.count, 0)
        XCTAssertEqual(try engine.apply(EngineCommand(kind: "undo")).tracks.first(where: { $0.id == track })?.cues.count, 2)
    }

    private func makeTrack(in engine: EngineSession) throws -> String {
        try XCTUnwrap(engine.apply(EngineCommand(kind: "appendTrack", name: "字幕")).tracks.last?.id)
    }

    func testMultipleKaraokeGroupsMergeInTextOrderWithOneUndo() throws {
        let engine = try EngineSession()
        let track = try makeTrack(in: engine)
        let initial = try append("字🧑‍🎨幕", on: track, from: 2, to: 5, in: engine)
        let generated = try cue(in: engine.apply(EngineCommand(kind: "generateKaraokeTiming", id: initial.id)), on: track)
        let clips = try XCTUnwrap(generated.karaoke)
        XCTAssertEqual(clips.count, 3)
        var merge = EngineCommand(kind: "mergeKaraokeClips", id: initial.id)
        merge.ids = [clips[0].id, clips[2].id]
        XCTAssertThrowsError(try engine.apply(merge))
        merge.ids = clips.reversed().map(\.id)
        let merged = try cue(in: engine.apply(merge), on: track)
        XCTAssertEqual(merged.karaoke?.count, 1)
        XCTAssertEqual(merged.karaoke?.first?.length, initial.text.utf16.count)
        XCTAssertEqual(merged.karaoke?.first?.id, clips[0].id)
        let undone = try cue(in: engine.apply(EngineCommand(kind: "undo")), on: track)
        XCTAssertEqual(undone.karaoke, clips)
        let ranges = undone.karaoke?.compactMap { undone.karaokeAuditionRange(for: $0, mediaOffset: -2.5, mediaDuration: 2) }
        XCTAssertEqual(ranges, [0..<0.5, 0.5..<1.5, 1.5..<2])
    }

    func testKaraokePresetDefaultsAndSelectionOverridesRoundTrip() throws {
        let engine = try EngineSession()
        let track = try makeTrack(in: engine)
        let initial = try append("唱歌", on: track, from: 0, to: 2, in: engine)
        _ = try engine.apply(EngineCommand(kind: "generateKaraokeTiming", id: initial.id))
        var apply = EngineCommand(kind: "applyKaraokePreset", id: initial.id, presetId: "project:" + initial.id,
                                  startIndex: 0, length: 0, karaokeState: "ACTIVE")
        let styled = try cue(in: engine.apply(apply), on: track)
        XCTAssertEqual(styled.karaokePresetName, initial.styleName)
        let presetID = try XCTUnwrap(styled.karaokePresetId)
        apply.presetId = "current"
        apply.length = 1
        apply.karaokeState = "INACTIVE"
        _ = try engine.apply(apply)
        let reader = try EngineSession()
        let reopened = try cue(in: reader.open(engine.save()), on: track)
        XCTAssertEqual(reopened.karaokePresetId, presetID)
        XCTAssertEqual(reopened.karaokeStyleSpans?.first?.inactive?.colorHex, initial.style?.colorHex)
        apply.presetId = nil
        let cleared = try cue(in: reader.apply(apply), on: track)
        XCTAssertEqual(cleared.karaokeStyleSpans?.isEmpty, true)
        XCTAssertEqual(cleared.karaokePresetId, presetID)
        apply.length = 0
        apply.karaokeState = "ACTIVE"
        XCTAssertNil(try cue(in: reader.apply(apply), on: track).karaokePresetId)
    }

    func testAuditionUsesContentOriginAndCropsToVisibleSubtitle() throws {
        let engine = try EngineSession()
        let track = try makeTrack(in: engine)
        let initial = try append("甲乙丙", on: track, from: 2, to: 5, in: engine)
        _ = try engine.apply(EngineCommand(kind: "generateKaraokeTiming", id: initial.id))
        let crop = EngineCommand(kind: "updateLayerTiming", id: initial.layerId, trackId: track,
                                 start: MediaTimestamp(seconds: 3.5), end: MediaTimestamp(seconds: 5))
        let trimmed = try cue(in: engine.apply(crop), on: track)
        XCTAssertEqual(trimmed.animationOffset?.seconds, 1.5)
        let clips = try XCTUnwrap(trimmed.karaoke)
        XCTAssertNil(trimmed.karaokeAuditionRange(for: clips[0], mediaOffset: 1, mediaDuration: 8))
        XCTAssertEqual(trimmed.karaokeAuditionRange(for: clips[1], mediaOffset: 1, mediaDuration: 8), 4.5..<5)
        XCTAssertEqual(trimmed.karaokeAuditionRange(for: nil, mediaOffset: 1, mediaDuration: 5.5), 4.5..<5.5)
    }

    private func append(_ text: String, on track: String, from start: Double, to end: Double,
                        in engine: EngineSession) throws -> SubtitleCue {
        let state = try engine.apply(EngineCommand(kind: "appendCue", trackId: track, text: text,
                                                  start: MediaTimestamp(seconds: start), end: MediaTimestamp(seconds: end)))
        return try XCTUnwrap(state.tracks.first(where: { $0.id == track })?.cues.last)
    }

    private func cue(in project: ProjectSnapshot, on track: String) throws -> SubtitleCue {
        try XCTUnwrap(project.tracks.first(where: { $0.id == track })?.cues.first)
    }
}
