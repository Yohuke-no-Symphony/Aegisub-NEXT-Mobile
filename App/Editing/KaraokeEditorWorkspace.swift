import Foundation
import Observation

@MainActor
@Observable
final class KaraokeEditorWorkspace {
    var viewport = KaraokeAxisViewport()
    var selection: Set<String> = []
    var primary: String?
    var multiSelect = false
    var snap = true
    var linked = false
    var showDurations = false
    var loop = false
    private var cueID: String?

    func synchronize(with cue: SubtitleCue) {
        if cueID != cue.id {
            cueID = cue.id
            viewport = KaraokeAxisViewport()
            selection.removeAll()
            primary = nil
            multiSelect = false
        }
        let clips = cue.karaoke ?? []
        selection.formIntersection(Set(clips.map(\.id)))
        if !selection.contains(primary ?? "") { primary = clips.first { selection.contains($0.id) }?.id }
    }

    func select(_ clip: SubtitleKaraokeClip?, among clips: [SubtitleKaraokeClip],
                toggling: Bool, currentTextRange: NSRange) -> NSRange {
        if let clip {
            if toggling, selection.remove(clip.id) != nil {
                if primary == clip.id { primary = clips.first { selection.contains($0.id) }?.id }
            } else {
                if toggling { selection.insert(clip.id) }
                else if !selection.contains(clip.id) { selection = [clip.id] }
                primary = clip.id
            }
        } else {
            selection.removeAll()
            primary = nil
        }
        return clips.first { $0.id == primary }?.range ?? NSRange(location: currentTextRange.location, length: 0)
    }

    func follow(_ range: NSRange, in cue: SubtitleCue) {
        let clip = (cue.karaoke ?? []).first {
            let end = NSMaxRange($0.range)
            return $0.startIndex <= range.location && end >= NSMaxRange(range)
                && (range.length > 0 || range.location < end || range.location == cue.text.utf16.count)
        }
        if let clip, clip.id == primary, range == clip.range { return }
        primary = clip?.id
        selection = clip.map { [$0.id] } ?? []
    }

    func canMerge(_ clips: [SubtitleKaraokeClip]) -> Bool {
        let chosen = clips.filter { selection.contains($0.id) }.sorted { $0.startIndex < $1.startIndex }
        guard chosen.count > 1 else { return false }
        return zip(chosen, chosen.dropFirst()).allSatisfy { first, second in
            NSMaxRange(first.range) == second.startIndex && !first.end.precedes(second.start)
                && !second.start.precedes(first.end) && first.highlightKind == second.highlightKind
        }
    }

    func canCreate(_ range: NSRange, text: String, cue: SubtitleCue) -> Bool {
        guard range.length > 0, Range(range, in: text) != nil else { return false }
        if !text.utf16.elementsEqual(cue.text.utf16) { return true }
        return !((cue.karaoke ?? []) + (cue.inactiveKaraoke ?? [])).contains { NSIntersectionRange(range, $0.range).length > 0 }
    }

    func text(for clip: SubtitleKaraokeClip, in cue: SubtitleCue) -> String {
        guard let range = Range(clip.range, in: cue.text) else { return "" }
        let text = cue.text[range]
        return text.allSatisfy(\.isWhitespace) ? String(localized: "空白", locale: MobileSettings.shared.locale) : String(text)
    }

    func intervalLabel(_ clip: SubtitleKaraokeClip, in cue: SubtitleCue) -> String {
        let offset = cue.animationOffset ?? KaraokeTimeMath.zero
        let start = KaraokeTimeMath.combine(clip.start, offset, subtract: true)
        let end = KaraokeTimeMath.combine(clip.end, offset, subtract: true)
        return [start, end].compactMap { $0.map(SceneTransformTime.display) }.joined(separator: " – ")
    }
}
