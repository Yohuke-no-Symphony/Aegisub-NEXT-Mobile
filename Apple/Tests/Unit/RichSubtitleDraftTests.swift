import SwiftUI
import UIKit
import XCTest
@testable import AegiNextMobile

@MainActor
final class RichSubtitleDraftTests: XCTestCase {
    func testUndoAfterSelectingAnotherCueKeepsTheEditedCueAndItsRedo() throws {
        let root = URL.temporaryDirectory.appending(path: UUID().uuidString)
        let name = UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: name))
        defer {
            defaults.removePersistentDomain(forName: name)
            try? FileManager.default.removeItem(at: root)
        }
        let session = WorkbenchSession(directory: root, defaults: defaults)
        session.initialize(windowID: name)
        session.addCue(start: 0, end: 1, text: "甲")
        let first = try XCTUnwrap(session.cue)
        session.addCue(start: 2, end: 3, text: "")
        let second = try XCTUnwrap(session.cue)
        session.setInsertionStyle(.init(bold: true), state: .normal, for: second)
        XCTAssertTrue(session.acceptSubtitleEdit("乙", range: NSRange(location: 0, length: 0),
                                                 selection: NSRange(location: 1, length: 0), cue: second))
        session.select(cue: first, track: try XCTUnwrap(session.track))
        session.undo()
        XCTAssertFalse(session.hasSubtitleDrafts)
        XCTAssertEqual(session.track?.cues.first { $0.id == second.id }?.text, "")
        session.redo()
        let restored = try XCTUnwrap(session.track?.cues.first { $0.id == second.id })
        XCTAssertEqual(restored.text, "乙")
        XCTAssertEqual(restored.inlineStyles?.first?.style.bold, true)
    }

    func testMarkedTextPublishesOnceAtOriginalCaret() throws {
        var value = "哈哈"
        let cursor = NSRange(location: 1, length: 0)
        var selection = cursor
        var edits: [NSRange] = []
        let editor = TextKitSelectionEditor(value: Binding(get: { value }, set: { value = $0 }),
                                            selection: Binding(get: { selection }, set: { selection = $0 }),
                                            onEdit: { text, range, next in
            edits.append(range)
            value = text
            selection = next
            return true
        })
        let view = SubtitleTextView(usingTextLayoutManager: true)
        view.text = value
        view.selectedRange = cursor
        let coordinator = editor.makeCoordinator()
        view.delegate = coordinator
        defer { withExtendedLifetime(coordinator) {} }
        view.setMarkedText("ha", selectedRange: NSRange(location: 2, length: 0))
        XCTAssertNotNil(view.markedTextRange)
        view.setMarkedText("哈", selectedRange: cursor)
        XCTAssertEqual(value, "哈哈")
        XCTAssertTrue(edits.isEmpty)
        view.unmarkText()
        XCTAssertEqual(edits, [cursor])
        XCTAssertEqual(value, "哈哈哈")
        XCTAssertEqual(selection, NSRange(location: 2, length: 0))
    }

    func testMarkedReplacementResolvesAtOriginalCaretAndKeepsUTF16Offsets() {
        let edit = SubtitleTextEdit(from: "👩‍💻哈哈", to: "👩‍💻哈哈哈", range: NSRange(location: 6, length: 0))
        XCTAssertEqual(edit.startIndex, 6)
        XCTAssertEqual(edit.length, 0)
        XCTAssertEqual(edit.text, "哈")
        let joined = SubtitleTextEdit(from: "a", to: "a\u{301}字", range: NSRange(location: 1, length: 0))
        XCTAssertEqual(joined.startIndex, 1)
        XCTAssertEqual(Array(joined.text.utf16), [0x301, 0x5b57])
    }

    func testCaretFormattingPersistsAcrossStatesAndRecoveryUntilCaretMoves() async throws {
        let root = FileManager.default.temporaryDirectory.appending(path: UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let name = UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: name))
        defer { defaults.removePersistentDomain(forName: name) }
        let session = WorkbenchSession(directory: root, defaults: defaults)
        session.initialize(windowID: "rich")
        session.addCue(start: 1, end: 4, text: "")
        let cue = try XCTUnwrap(session.cue)
        let start = NSRange(location: 0, length: 0)
        let next = NSRange(location: 1, length: 0)
        session.setInsertionStyle(.init(bold: true), state: .normal, for: cue)
        session.setInsertionStyle(.init(colorHex: "#123456"), state: .active, for: cue)
        session.setInsertionStyle(.init(outlineWidth: 0), state: .inactive, for: cue)
        XCTAssertFalse(session.hasSubtitleDrafts)
        XCTAssertTrue(session.acceptSubtitleEdit("好", range: start, selection: next, cue: cue))
        session.setRichSelection(next, for: cue)
        XCTAssertNotNil(session.insertionStyle(for: cue))
        XCTAssertTrue(session.acceptSubtitleEdit("好\n ", range: next, selection: NSRange(location: 3, length: 0), cue: cue))
        session.setRichSelection(start, for: cue)
        XCTAssertNil(session.insertionStyle(for: cue))
        XCTAssertEqual(session.cue?.text, "")
        session.flushRecovery()
        let recovered = WorkbenchSession(directory: root, defaults: defaults)
        recovered.prepareWelcome(windowID: "rich")
        await recovered.restorePreviousProject(windowID: "rich")
        let restored = try XCTUnwrap(recovered.cue)
        XCTAssertTrue(recovered.commitSubtitleDraft(restored))
        XCTAssertEqual(recovered.cue?.text, "好\n ")
        XCTAssertEqual(recovered.cue?.inlineStyles?.first?.length, 3)
        XCTAssertEqual(recovered.cue?.karaokeStyleSpans?.first?.active?.colorHex, "#123456")
        XCTAssertEqual(recovered.cue?.karaokeStyleSpans?.first?.inactive?.outlineWidth, 0)
        recovered.undo()
        XCTAssertEqual(recovered.cue?.text, "")
    }
}
