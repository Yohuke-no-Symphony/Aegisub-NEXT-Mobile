import SwiftUI

struct KaraokeClipInspector: View {
    let session: WorkbenchSession
    let cue: SubtitleCue
    let clip: SubtitleKaraokeClip
    let linked: Bool
    let close: () -> Void

    @State private var start: String
    @State private var end: String
    @State private var duration: String
    @State private var delay: String
    @State private var editsDuration = false
    @State private var validation: LocalizedStringKey?

    init(session: WorkbenchSession, cue: SubtitleCue, clip: SubtitleKaraokeClip, linked: Bool, close: @escaping () -> Void) {
        self.session = session
        self.cue = cue
        self.clip = clip
        self.linked = linked
        self.close = close
        let offset = cue.animationOffset ?? KaraokeTimeMath.zero
        _start = State(initialValue: Self.difference(clip.start, offset))
        _end = State(initialValue: Self.difference(clip.end, offset))
        _duration = State(initialValue: Self.difference(clip.end, clip.start))
        _delay = State(initialValue: Self.leading(cue))
    }

    private static func difference(_ time: MediaTimestamp, _ origin: MediaTimestamp) -> String {
        KaraokeTimeMath.combine(time, origin, subtract: true).map(SceneTransformTime.display) ?? ""
    }

    private static func leading(_ cue: SubtitleCue) -> String {
        guard let earliest = cue.karaoke?.min(by: { $0.start.precedes($1.start) }) else { return "" }
        return difference(earliest.start, cue.animationOffset ?? KaraokeTimeMath.zero)
    }

    private var offset: MediaTimestamp { cue.animationOffset ?? KaraokeTimeMath.zero }
    private var startChanged: Bool { start != Self.difference(clip.start, offset) }
    private var endChanged: Bool { !editsDuration && end != Self.difference(clip.end, offset) }
    private var durationChanged: Bool { editsDuration && duration != Self.difference(clip.end, clip.start) }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    field("相对起点", $start, "start")
                    field("相对终点", Binding(get: { end }, set: {
                        editsDuration = false
                        end = $0
                    }), "end")
                    field("时长", Binding(get: { duration }, set: {
                        editsDuration = true
                        duration = $0
                    }), "duration")
                    Button("应用计时", action: commit)
                        .disabled(!startChanged && !endChanged && !durationChanged)
                        .accessibilityIdentifier("subtitles.karaoke.apply")
                    if let validation { Text(validation).foregroundStyle(WorkbenchTheme.warning) }
                }
                Section {
                    Picker("高亮方式", selection: Binding(get: { clip.highlightKind }, set: changeHighlight)) {
                        ForEach(KaraokeHighlightKind.allCases) { option in
                            Text(LocalizedStringKey(option.title)).tag(option)
                        }
                    }
                    field("句前留白", $delay, "delay")
                    Button("设置句前留白", action: commitDelay)
                        .disabled(delay == Self.leading(cue))
                    Button("删除计时组", role: .destructive) {
                        if perform(EngineCommand(kind: "removeKaraokeClip", id: cue.id, karaokeClipId: clip.id)) { close() }
                    }
                }
            }
            .navigationTitle("编辑计时组")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("关闭", action: close) }
            }
        }
        .presentationDetents([.medium, .large])
        .onChange(of: cue) { old, new in
            guard let before = old.karaoke?.first(where: { $0.id == clip.id }),
                  let after = new.karaoke?.first(where: { $0.id == clip.id }) else { close(); return }
            if before.start != after.start || before.end != after.end || old.animationOffset != new.animationOffset {
                start = Self.difference(after.start, offset)
                end = Self.difference(after.end, offset)
                duration = Self.difference(after.end, after.start)
                editsDuration = false
                validation = nil
            }
            if Self.leading(old) != Self.leading(new) { delay = Self.leading(new) }
        }
    }

    private func field(_ label: LocalizedStringKey, _ value: Binding<String>, _ id: String) -> some View {
        LabeledContent {
            TextField(label, text: value)
                .keyboardType(.numbersAndPunctuation)
                .font(.body.monospacedDigit())
                .multilineTextAlignment(.trailing)
                .accessibilityIdentifier("subtitles.karaoke.\(id)")
        } label: { Text(label) }
    }

    private func changeHighlight(_ kind: KaraokeHighlightKind) {
        var command = EngineCommand(kind: "karaokeHighlightKind", id: cue.id, karaokeClipId: clip.id)
        command.highlightKind = kind.rawValue
        _ = perform(command)
    }

    private func commitDelay() {
        guard let relative = SceneTransformTime.parse(delay), let content = KaraokeTimeMath.combine(relative, offset), content.numerator >= 0 else {
            validation = "请输入有效的句前留白时间。"
            return
        }
        var command = EngineCommand(kind: "karaokeLeadingDelay", id: cue.id)
        command.start = relative
        if perform(command) { validation = nil }
    }

    private func commit() {
        guard let begin = SceneTransformTime.parse(start), let contentStart = KaraokeTimeMath.combine(begin, offset), contentStart.numerator >= 0 else {
            validation = "计时起点不能早于内容原点。"
            return
        }
        var command = EngineCommand(kind: "updateKaraokeClip", id: cue.id, karaokeClipId: clip.id)
        if startChanged { command.start = begin }
        if editsDuration {
            guard let span = SceneTransformTime.parse(duration), span.numerator > 0 else {
                validation = "计时结束须晚于开始。"
                return
            }
            command.time = span
        } else {
            guard let finish = SceneTransformTime.parse(end), begin.precedes(finish) else {
                validation = "计时结束须晚于开始。"
                return
            }
            if endChanged { command.end = finish }
        }
        command.linked = linked
        if perform(command) { close() }
    }

    private func perform(_ command: EngineCommand) -> Bool {
        guard session.cue == cue, session.applySubtitleEdit(command, cue: cue) else { return false }
        session.media.stopKaraokeAudition()
        return true
    }
}
