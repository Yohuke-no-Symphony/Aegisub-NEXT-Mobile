import Foundation

extension WorkbenchSession {
    var canAuditionSubtitle: Bool {
        guard let cue else { return false }
        return !isSavingProject && selectedSceneLayerID == cue.layerId && media.hasAudio && media.duration > 0
    }

    func auditionSubtitle(_ command: MobileShortcut) {
        guard canAuditionSubtitle, let cue,
              let range = command.auditionRange(start: cue.start.seconds, end: cue.end.seconds, origin: playbackOffset,
                                                duration: media.duration, milliseconds: MobileSettings.shared.auditionMilliseconds),
              commitSubtitleDraft(cue) else { return }
        media.audition(from: range.lowerBound, to: range.upperBound)
    }

    func auditionKaraoke(cue: SubtitleCue, clip: SubtitleKaraokeClip?, loop: Bool) {
        guard canAuditionSubtitle, self.cue?.id == cue.id, commitSubtitleDraft(cue),
              let current = self.cue else { return }
        let currentClip = clip.flatMap { selected in current.karaoke?.first { $0.id == selected.id } }
        guard clip == nil || currentClip != nil,
              let range = current.karaokeAuditionRange(for: currentClip, mediaOffset: playbackOffset,
                                                       mediaDuration: media.duration) else { return }
        media.auditionKaraoke(range, loop: loop)
    }

    func splitSubtitle(_ cue: SubtitleCue) {
        let time = projectTime
        guard time > cue.start.seconds, time < cue.end.seconds else {
            errorMessage = "播放头须位于字幕起止之间。"
            return
        }
        var command = EngineCommand(kind: "splitSubtitle", id: cue.id)
        command.time = MediaTimestamp(seconds: time)
        _ = applySubtitleEdit(command, cue: cue)
    }

    func mergeSubtitles(_ cues: [SubtitleCue]) -> Bool {
        guard cues.count > 1 else { return false }
        var command = EngineCommand(kind: "mergeSubtitles")
        command.ids = cues.map(\.id)
        command.drafts = Dictionary(uniqueKeysWithValues: cues.compactMap { cue in
            let draft = draftText(for: cue)
            return richDrafts[cue.id] == nil && draft.utf16.elementsEqual(cue.text.utf16) ? nil : (cue.id, draft)
        })
        command.richDrafts = richDrafts.filter { command.drafts?[$0.key] != nil }
        if perform(command) {
            for cue in cues { setDraftText(cue.text, for: cue) }
            cueID = cues.min(by: { $0.start.seconds < $1.start.seconds })?.id
            return true
        }
        return false
    }

    func removeSubtitles(_ cues: [SubtitleCue]) -> Bool {
        var command = EngineCommand(kind: "removeSubtitles")
        command.ids = cues.map(\.id)
        let removed = perform(command)
        if removed {
            for cue in cues { setDraftText(cue.text, for: cue) }
        }
        return removed
    }

    func shiftSubtitles(_ cues: [SubtitleCue], milliseconds: Int64) {
        var command = EngineCommand(kind: "shiftSubtitles")
        command.ids = cues.map(\.id)
        command.time = MediaTimestamp(numerator: milliseconds, denominator: 1_000)
        perform(command)
    }

    func tagSubtitles(_ cues: [SubtitleCue], tag: SubtitleColorTag?) {
        var command = EngineCommand(kind: "tagSubtitles")
        command.ids = cues.map(\.id)
        command.colorTagId = tag?.id
        if let tag, snapshot?.colorTags?.contains(where: { $0.id == tag.id }) != true {
            command.name = tag.name
            command.colorHex = tag.colorHex
        }
        perform(command)
    }

    @discardableResult
    func commitSubtitleDraft(_ cue: SubtitleCue) -> Bool {
        let current = track?.cues.first(where: { $0.id == cue.id }) ?? cue
        return replaceText(draftText(for: current), cue: current)
    }

    @discardableResult
    func applySubtitleEdit(_ command: EngineCommand, cue: SubtitleCue) -> Bool {
        let text = draftText(for: cue)
        var change = command
        change.baseText = richDrafts[cue.id]?.baseText
        change.textEdits = richDrafts[cue.id]?.textEdits
        if change.textEdits != nil || !text.utf16.elementsEqual(cue.text.utf16) { change.draftText = text }
        guard perform(change) else { return false }
        clearSubtitleDraft(cue.id)
        return true
    }
}

extension MobileShortcut {
    func auditionRange(start: Double, end: Double, origin: Double, duration: Double, milliseconds: Int) -> Range<Double>? {
        let length = Double(milliseconds) / 1000
        var from = start + origin
        var to = end + origin
        switch self {
        case .auditionBeforeSubtitle:
            to = from
            from -= length
        case .auditionAfterSubtitle:
            from = to
            to += length
        case .auditionSubtitleBegin:
            to = min(to, from + length)
        case .auditionSubtitleEnd:
            from = max(from, to - length)
        case .auditionSubtitle:
            break
        default:
            return nil
        }
        from = max(0, origin, from)
        to = min(duration, to)
        return from < to ? from..<to : nil
    }
}
