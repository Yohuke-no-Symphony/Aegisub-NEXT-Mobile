import Foundation

struct SubtitleInsertionStyle: Codable, Equatable {
    var body: SubtitleAppearance?
    var active: SubtitleAppearance?
    var inactive: SubtitleAppearance?

    subscript(state: KaraokeEditingState) -> SubtitleAppearance? {
        get {
            switch state {
            case .normal: body
            case .active: active
            case .inactive: inactive
            }
        }
        set {
            switch state {
            case .normal: body = newValue
            case .active: active = newValue
            case .inactive: inactive = newValue
            }
        }
    }
}

struct SubtitleTextEdit: Codable {
    let startIndex: Int
    let length: Int
    let text: String
    let insertionStyle: SubtitleInsertionStyle?

    init(from old: String, to new: String, range: NSRange?, insertionStyle: SubtitleInsertionStyle? = nil) {
        let before = old as NSString
        let after = new as NSString
        let delta = after.length - before.length
        // A marked range can change several times. Retain the original range when the committed
        // prefix and suffix still match, even when every character in the line is identical.
        if let range, Range(range, in: old) != nil, range.length + delta >= 0,
           before.substring(to: range.location).utf16.elementsEqual(after.substring(to: range.location).utf16),
           before.substring(from: NSMaxRange(range)).utf16.elementsEqual(after.substring(from: NSMaxRange(range) + delta).utf16) {
            startIndex = range.location
            length = range.length
            text = after.substring(with: NSRange(location: startIndex, length: range.length + delta))
        } else {
            var start = 0
            var end = before.length
            while start < min(before.length, after.length), before.character(at: start) == after.character(at: start) {
                start += 1
            }
            while start > 0, Range(NSRange(location: start, length: 0), in: old) == nil { start -= 1 }
            while end > start, end + delta > start, before.character(at: end - 1) == after.character(at: end + delta - 1) {
                end -= 1
            }
            while end < before.length, Range(NSRange(location: end, length: 0), in: old) == nil { end += 1 }
            startIndex = start
            length = end - start
            text = after.substring(with: NSRange(location: start, length: length + delta))
        }
        self.insertionStyle = length == 0 ? insertionStyle : nil
    }
}

struct RichSubtitleDraft: Codable {
    let baseText: String
    var textEdits: [SubtitleTextEdit] = []

    func preview(id: String, text: String, engine: EngineSession) throws -> SubtitleCue {
        let request = EngineCommand(kind: "previewSubtitleDraft", id: id, text: text,
                                    baseText: baseText, textEdits: textEdits)
        return try engine.query(request, as: SubtitleCue.self)
    }
}

extension SubtitleCue {
    func rangeStyle(at offset: Int, state: KaraokeEditingState) -> SubtitleAppearance? {
        let spans = state == .normal ? inlineStyles ?? [] : karaokeSpans(for: state)
        return spans.first { $0.startIndex <= offset && offset < $0.startIndex + $0.length }?.style
    }

    func formatting(at selection: NSRange, state: KaraokeEditingState, pending: SubtitleInsertionStyle?) -> SubtitleAppearance {
        let offset = min(selection.location, max(0, text.utf16.count - 1))
        let insertion = selection.length == 0 ? pending : nil
        var result = style ?? SubtitleAppearance()
        if let body = insertion?.body ?? rangeStyle(at: offset, state: .normal) {
            result = result.overlaying(body)
        }
        if state != .normal {
            if let visual = karaokeDefaults(for: state).first(where: {
                $0.startIndex <= offset && offset < $0.startIndex + $0.length
            }) {
                result = result.overlaying(visual.style)
            }
            if let visual = insertion?[state] ?? rangeStyle(at: offset, state: state) {
                result = result.overlaying(visual)
            }
        }
        return result
    }
}
