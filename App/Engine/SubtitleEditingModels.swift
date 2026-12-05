import Foundation

struct SubtitleColorTag: Decodable, Identifiable, Hashable {
    let id: String
    let name: String
    let colorHex: String

    static let defaults = [
        SubtitleColorTag(id: "0e0d8321-3a40-4111-a85f-33ef47e17101", name: "红", colorHex: "#FF3B30"),
        SubtitleColorTag(id: "0e0d8321-3a40-4111-a85f-33ef47e17102", name: "橙", colorHex: "#FF9500"),
        SubtitleColorTag(id: "0e0d8321-3a40-4111-a85f-33ef47e17103", name: "黄", colorHex: "#FFCC00"),
        SubtitleColorTag(id: "0e0d8321-3a40-4111-a85f-33ef47e17104", name: "绿", colorHex: "#34C759"),
        SubtitleColorTag(id: "0e0d8321-3a40-4111-a85f-33ef47e17105", name: "蓝", colorHex: "#007AFF"),
        SubtitleColorTag(id: "0e0d8321-3a40-4111-a85f-33ef47e17106", name: "紫", colorHex: "#AF52DE"),
        SubtitleColorTag(id: "0e0d8321-3a40-4111-a85f-33ef47e17107", name: "灰", colorHex: "#8E8E93")
    ]
}

enum KaraokeHighlightKind: String, CaseIterable, Codable, Identifiable {
    case step = "STEP"
    case sweep = "SWEEP"
    case outlineStep = "OUTLINE_STEP"

    var id: Self { self }

    var title: String {
        switch self {
        case .step: "整段高亮"
        case .sweep: "渐进高亮"
        case .outlineStep: "描边高亮"
        }
    }
}

enum KaraokeEditingState: String, CaseIterable, Identifiable {
    case normal
    case inactive = "INACTIVE"
    case active = "ACTIVE"

    var id: Self { self }

    var title: String {
        switch self {
        case .normal: "正文"
        case .inactive: "演唱前"
        case .active: "高亮后"
        }
    }
}

struct SubtitleKaraokeClip: Decodable, Identifiable, Hashable {
    let id: String
    let startIndex: Int
    let length: Int
    let start: MediaTimestamp
    let end: MediaTimestamp
    let highlightKind: KaraokeHighlightKind
    let colorHex: String

    var range: NSRange { NSRange(location: startIndex, length: length) }
}

struct SubtitleKaraokeStyleSpan: Decodable, Hashable {
    let startIndex: Int
    let length: Int
    let active: SubtitleAppearance?
    let inactive: SubtitleAppearance?
}

extension SubtitleCue {
    var hasKaraokeTiming: Bool { !(karaoke?.isEmpty ?? true) }

    var subtitleType: String {
        if hasKaraokeTiming { return "卡拉 OK" }
        return inlineStyles?.isEmpty == false ? "富文本" : "纯文本"
    }

    var subtitleDuration: Double { end.seconds - start.seconds }

    func karaokeAuditionRange(for clip: SubtitleKaraokeClip?, mediaOffset: Double, mediaDuration: Double) -> Range<Double>? {
        let origin = start.seconds - (animationOffset?.seconds ?? 0)
        let from = max(start.seconds, clip.map { origin + $0.start.seconds } ?? start.seconds)
        let to = min(end.seconds, clip.map { origin + $0.end.seconds } ?? end.seconds)
        let lower = max(0, from + mediaOffset)
        let upper = min(mediaDuration, to + mediaOffset)
        return lower < upper ? lower..<upper : nil
    }

    func karaokeDefaults(for state: KaraokeEditingState) -> [InlineSubtitleStyle] {
        switch state {
        case .normal, .inactive:
            []
        case .active:
            if let karaokeHighlightStyle {
                [InlineSubtitleStyle(startIndex: 0, length: text.utf16.count, style: karaokeHighlightStyle)]
            } else {
                (karaoke ?? []).map {
                    InlineSubtitleStyle(startIndex: $0.startIndex, length: $0.length,
                                        style: SubtitleAppearance(colorHex: $0.colorHex))
                }
            }
        }
    }

    func karaokeSpans(for state: KaraokeEditingState) -> [InlineSubtitleStyle] {
        switch state {
        case .normal:
            []
        case .active, .inactive:
            (karaokeStyleSpans ?? []).compactMap { span in
                (state == .active ? span.active : span.inactive).map {
                    InlineSubtitleStyle(startIndex: span.startIndex, length: span.length, style: $0)
                }
            }
        }
    }
}
