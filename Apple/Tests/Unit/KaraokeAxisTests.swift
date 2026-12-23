import XCTest
@testable import AegiNextMobile

final class KaraokeAxisTests: XCTestCase {
    func testTouchDownChoosesOneEdgeInTheCorrectOverlapLaneEvenForTinyGroups() throws {
        let early = clip("short", 0, time(0), time(1, 50_000))
        let long = clip("long", 1, time(0), time(2))
        let late = clip("late", 2, time(2), time(3))
        let clips = [late, long, early]
        let layout = KaraokeAxisLayout(width: 320, clips: clips, offset: 0, duration: 3, viewport: .init())
        XCTAssertEqual(layout.lanes, ["short": 0, "long": 1, "late": 0])
        let body = layout.box(early).body
        let left = try XCTUnwrap(layout.hit(.init(x: body.minX + body.width * 0.25, y: body.midY), clips: clips))
        let right = try XCTUnwrap(layout.hit(.init(x: body.minX + body.width * 0.75, y: body.midY), clips: clips))
        XCTAssertEqual(left.part, .start)
        XCTAssertEqual(right.part, .end)
        XCTAssertEqual(layout.hit(.init(x: body.midX, y: body.midY + KaraokeAxisLayout.laneHeight), clips: clips)?.clip.id, long.id)
        XCTAssertNil(layout.hit(.init(x: 0, y: body.midY), clips: clips))
    }

    func testDraggingAcrossMidpointStillChangesOnlyTheOriginallyPressedEdge() throws {
        let target = clip("target", 0, time(1, 7), time(15, 7))
        let cue = cue([target], offset: time(1, 14))
        let layout = KaraokeAxisLayout(width: 448, clips: [target], offset: 0, duration: 4, viewport: .init())
        let body = layout.box(target).body
        let left = try XCTUnwrap(layout.hit(.init(x: body.midX - 1, y: body.midY), clips: [target]))
        let right = try XCTUnwrap(layout.hit(.init(x: body.midX + 1, y: body.midY), clips: [target]))
        let startDrag = try XCTUnwrap(KaraokeAxisDrag(hit: left, cue: cue, linked: false, snap: false, scale: layout.scale))
        let endDrag = try XCTUnwrap(KaraokeAxisDrag(hit: right, cue: cue, linked: false, snap: false, scale: layout.scale))
        let changeStart = try XCTUnwrap(startDrag.command(for: cue.id, delta: try XCTUnwrap(startDrag.delta(for: 25))))
        let changeEnd = try XCTUnwrap(endDrag.command(for: cue.id, delta: try XCTUnwrap(endDrag.delta(for: -25))))
        XCTAssertEqual(changeStart.start, time(9, 28))
        XCTAssertNil(changeStart.end)
        XCTAssertEqual(changeEnd.end, time(51, 28))
        XCTAssertNil(changeEnd.start)
        XCTAssertNil(startDrag.command(for: cue.id, delta: try XCTUnwrap(startDrag.delta(for: 0))))
    }

    func testTinyRationalGroupCannotCollapseWhenItsLeftHalfIsDraggedBeyondItsEnd() throws {
        let target = clip("tiny", 0, time(1, 7), time(10_000_007, 70_000_000))
        let cue = cue([target], offset: time(1, 14))
        let drag = try XCTUnwrap(KaraokeAxisDrag(hit: .init(clip: target, part: .start), cue: cue, linked: false, snap: false, scale: 130))
        XCTAssertEqual(try XCTUnwrap(drag.delta(for: 15)), KaraokeTimeMath.zero)
    }

    func testLinkedTrimClampsMovingPredecessorAtContentOriginAndSnapIgnoresMovingPeers() throws {
        let previous = clip("previous", 0, time(1, 5), time(3, 5))
        let target = clip("target", 1, time(1), time(2))
        let next = clip("next", 2, time(13, 5), time(3))
        let cue = cue([previous, target, next])
        let startDrag = try XCTUnwrap(KaraokeAxisDrag(hit: .init(clip: target, part: .start), cue: cue, linked: true, snap: false, scale: 100))
        let clamped = try XCTUnwrap(startDrag.delta(for: -80))
        XCTAssertEqual(clamped, time(-1, 5))
        XCTAssertEqual(startDrag.adjustment(for: previous, delta: clamped).end, -0.2, accuracy: 0.000_001)
        XCTAssertEqual(startDrag.adjustment(for: next, delta: clamped).start, 0)

        let free = try XCTUnwrap(KaraokeAxisDrag(hit: .init(clip: target, part: .end), cue: cue, linked: false, snap: true, scale: 100))
        let linked = try XCTUnwrap(KaraokeAxisDrag(hit: .init(clip: target, part: .end), cue: cue, linked: true, snap: true, scale: 100))
        XCTAssertEqual(try XCTUnwrap(free.delta(for: 56)), time(3, 5))
        XCTAssertEqual(try XCTUnwrap(linked.delta(for: 56)), time(14, 25))
    }

    @MainActor
    func testSelectionTracksTextAndMergesOnlyContiguousCompatibleGroups() {
        let first = clip("first", 0, time(0), time(1, 3))
        let second = clip("second", 1, time(2, 6), time(1))
        let third = clip("third", 2, time(3), time(4))
        let groups = [first, second, third]
        let workspace = KaraokeEditorWorkspace()
        workspace.follow(NSRange(location: 1, length: 1), in: cue(groups))
        XCTAssertEqual(workspace.primary, second.id)
        _ = workspace.select(first, among: groups, toggling: true, currentTextRange: second.range)
        workspace.follow(first.range, in: cue(groups))
        XCTAssertTrue(workspace.canMerge(groups))
        _ = workspace.select(third, among: groups, toggling: true, currentTextRange: first.range)
        XCTAssertFalse(workspace.canMerge(groups))
        workspace.follow(NSRange(location: 0, length: 2), in: cue(groups))
        XCTAssertNil(workspace.primary)
        XCTAssertTrue(workspace.selection.isEmpty)
        XCTAssertFalse(workspace.canCreate(first.range, text: "abcd", cue: cue(groups)))
        XCTAssertTrue(workspace.canCreate(NSRange(location: 3, length: 1), text: "abcd", cue: cue(groups)))
    }

    @MainActor
    func testClearingAxisSelectionCollapsesTheTextAndReopeningWorkspacePreservesDeselection() {
        let group = clip("solo", 0, time(0), time(1))
        let line = cue([group])
        let workspace = KaraokeEditorWorkspace()
        workspace.synchronize(with: line)
        let selected = workspace.select(group, among: [group], toggling: true, currentTextRange: .init(location: 0, length: 0))
        XCTAssertEqual(selected, group.range)
        let collapsed = workspace.select(group, among: [group], toggling: true, currentTextRange: selected)
        XCTAssertEqual(collapsed, NSRange(location: 0, length: 0))
        XCTAssertNil(workspace.primary)
        workspace.synchronize(with: line)
        XCTAssertTrue(workspace.selection.isEmpty)
        workspace.follow(collapsed, in: line)
        XCTAssertEqual(workspace.primary, group.id)
        let blankTap = workspace.select(nil, among: [group], toggling: false, currentTextRange: selected)
        XCTAssertEqual(blankTap, collapsed)
        XCTAssertNil(workspace.primary)
    }

    private func time(_ n: Int64, _ d: Int64 = 1) -> MediaTimestamp { .init(numerator: n, denominator: d) }

    private func clip(_ id: String, _ index: Int, _ start: MediaTimestamp, _ end: MediaTimestamp) -> SubtitleKaraokeClip {
        .init(id: id, startIndex: index, length: 1, start: start, end: end, highlightKind: .sweep, colorHex: "#FFAC15")
    }

    private func cue(_ clips: [SubtitleKaraokeClip], offset: MediaTimestamp = .init(numerator: 0, denominator: 1)) -> SubtitleCue {
        .init(id: "cue", layerId: "layer", start: time(3), end: time(7), text: "abcd", styleName: nil,
              style: nil, inlineStyles: nil, effects: nil, opacity: nil, transform: nil, colorTagId: nil,
              karaoke: clips, inactiveKaraoke: nil, karaokeStyleSpans: nil, karaokeHighlightStyle: nil,
              karaokePresetId: nil, karaokePresetName: nil, animationOffset: offset, speakerId: nil)
    }
}
