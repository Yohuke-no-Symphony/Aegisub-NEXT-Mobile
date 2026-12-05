import SwiftUI

struct KaraokeTimingEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue

    @State private var selectedID: String?
    @State private var start = ""
    @State private var end = ""
    @State private var duration = ""
    @State private var usesDuration = false
    @State private var delay = ""
    @State private var linked = false
    @State private var adding = false
    @State private var creationStart = ""
    @State private var creationEnd = ""

    private var clips: [SubtitleKaraokeClip] { cue.karaoke ?? [] }
    private var offset: Double { cue.animationOffset?.seconds ?? 0 }
    private var selected: SubtitleKaraokeClip? { clips.first { $0.id == selectedID } }
    private var range: NSRange { session.richSelection(for: cue) }

    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            HStack {
                Text("卡拉 OK").font(.subheadline.weight(.semibold))
                Spacer(minLength: 4)
                Button(clips.isEmpty ? "启用" : "停用", systemImage: clips.isEmpty ? "music.note" : "pause") {
                    var command = EngineCommand(kind: "toggleKaraoke", id: cue.id)
                    command.isEnabled = clips.isEmpty
                    session.applySubtitleEdit(command, cue: cue)
                }
                .disabled(session.draftText(for: cue).isEmpty)
                .accessibilityIdentifier("subtitles.karaoke.toggle")
                Button("选区计时", systemImage: "plus.circle", action: startCreation)
                    .disabled(range.length == 0)
                    .accessibilityIdentifier("subtitles.karaoke.add")
            }
            .buttonStyle(.borderless)
            if !clips.isEmpty {
                strip
                if let selected { timingFields(selected) }
                HStack {
                    timeField("句前留白", text: $delay)
                    Button("设置", action: commitDelay)
                        .disabled(delay == leadingDelayText)
                }
            } else if cue.inactiveKaraoke?.isEmpty == false {
                Text("已停用 · \(cue.inactiveKaraoke?.count ?? 0) 组计时")
                    .foregroundStyle(.secondary)
            }
        }
        .font(.caption)
        .accessibilityIdentifier("subtitles.karaoke.editor")
        .onChange(of: clips, initial: true) { _, next in
            if !next.contains(where: { $0.id == selectedID }) { selectedID = next.first?.id }
            loadTiming()
        }
        .alert("添加选区计时", isPresented: $adding) {
            TextField("相对起点", text: $creationStart).keyboardType(.numbersAndPunctuation)
            TextField("相对终点", text: $creationEnd).keyboardType(.numbersAndPunctuation)
            Button("新增", action: createClip)
            Button("取消", role: .cancel) {}
        } message: {
            Text("输入相对于字幕起点的时间。")
        }
    }

    private var strip: some View {
        ScrollView(.horizontal) {
            LazyHStack(spacing: 5) {
                ForEach(clips) { clip in
                    Button {
                        selectedID = clip.id
                        session.setRichSelection(clip.range, for: cue)
                        loadTiming()
                    } label: {
                        VStack(alignment: .leading, spacing: 3) {
                            Text(text(for: clip))
                                .font(.caption.weight(.medium))
                                .lineLimit(1)
                            Text(relative(clip.start))
                                .font(.caption2.monospacedDigit())
                                .foregroundStyle(.secondary)
                        }
                        .padding(.horizontal, 7)
                        .padding(.vertical, 5)
                        .frame(minWidth: 65, maxWidth: 120, alignment: .leading)
                        .background(.background.opacity(0.35), in: RoundedRectangle(cornerRadius: 6))
                        .overlay(alignment: .bottom) {
                            Capsule().fill(selectedID == clip.id ? WorkbenchTheme.accent : StyleColor.color(clip.colorHex))
                                .frame(height: 2)
                        }
                    }
                    .buttonStyle(.plain)
                    .accessibilityAddTraits(selectedID == clip.id ? .isSelected : [])
                }
            }
        }
        .fixedSize(horizontal: false, vertical: true)
    }

    private func timingFields(_ clip: SubtitleKaraokeClip) -> some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack {
                timeField("相对起点", text: intervalField($start))
                timeField("相对终点", text: intervalField($end))
                timeField("时长", text: intervalField($duration, editsDuration: true))
                Button("应用计时", systemImage: "checkmark.circle") { commitTiming(clip) }
                    .labelStyle(.iconOnly)
                    .disabled(start == relative(clip.start) &&
                        (usesDuration ? duration == displayDuration(clip) : end == relative(clip.end)))
            }
            HStack {
                Toggle("联动", isOn: $linked)
                    .toggleStyle(.button)
                Menu {
                    Picker("高亮方式", selection: Binding(
                        get: { clip.highlightKind },
                        set: { kind in
                            var command = EngineCommand(kind: "karaokeHighlightKind", id: cue.id, karaokeClipId: clip.id)
                            command.highlightKind = kind.rawValue
                            session.applySubtitleEdit(command, cue: cue)
                        }
                    )) {
                        ForEach(KaraokeHighlightKind.allCases) { option in
                            Text(option.title).tag(option)
                        }
                    }
                    Divider()
                    Button("按字符拆分", systemImage: "arrow.triangle.branch") { edit("splitKaraokeClip", clip: clip) }
                        .disabled(text(for: clip).count < 2)
                    Button("与下一组合并", systemImage: "arrow.triangle.merge") {
                        guard let next = nextClip(after: clip) else { return }
                        var command = EngineCommand(kind: "mergeKaraokeClips", id: cue.id, karaokeClipId: clip.id)
                        command.secondId = next.id
                        session.applySubtitleEdit(command, cue: cue)
                    }
                    .disabled(nextClip(after: clip) == nil)
                    Button("删除计时组", systemImage: "trash", role: .destructive) { edit("removeKaraokeClip", clip: clip) }
                } label: {
                    Label(clip.highlightKind.title, systemImage: "ellipsis.circle")
                }
                Spacer(minLength: 0)
            }
        }
    }

    private func timeField(_ label: String, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(label).foregroundStyle(.secondary)
            TextField(label, text: text)
                .font(.caption.monospacedDigit())
                .keyboardType(.numbersAndPunctuation)
                .textFieldStyle(.roundedBorder)
        }
    }

    private func intervalField(_ value: Binding<String>, editsDuration: Bool = false) -> Binding<String> {
        Binding(get: { value.wrappedValue }, set: {
            value.wrappedValue = $0
            usesDuration = editsDuration
        })
    }

    private var leadingDelayText: String {
        clips.min { $0.start.seconds < $1.start.seconds }.map { relative($0.start) } ?? ""
    }

    private func text(for clip: SubtitleKaraokeClip) -> String {
        guard let range = Range(clip.range, in: cue.text) else { return "" }
        let text = String(cue.text[range])
        return text.allSatisfy(\.isWhitespace) ? "空白" : text
    }

    private func relative(_ time: MediaTimestamp) -> String {
        let value = time.seconds - offset
        let display = MediaTimestamp(seconds: abs(value)).display
        return value < -0.0005 ? "-" + display : display
    }

    private func parseRelative(_ input: String) -> MediaTimestamp? {
        let value = input.trimmingCharacters(in: .whitespacesAndNewlines)
        if value.hasPrefix("-"), let absolute = MediaTimestamp.parse(String(value.dropFirst())) {
            return MediaTimestamp(numerator: -absolute.numerator, denominator: absolute.denominator)
        }
        return MediaTimestamp.parse(value)
    }

    private func loadTiming() {
        start = selected.map { relative($0.start) } ?? ""
        end = selected.map { relative($0.end) } ?? ""
        duration = selected.map(displayDuration) ?? ""
        usesDuration = false
        delay = leadingDelayText
    }

    private func displayDuration(_ clip: SubtitleKaraokeClip) -> String {
        MediaTimestamp(seconds: clip.end.seconds - clip.start.seconds).display
    }

    private func startCreation() {
        let cursor = min(cue.subtitleDuration, max(0, session.projectTime - cue.start.seconds))
        let after = max(cursor + 0.08, cue.subtitleDuration)
        creationStart = MediaTimestamp(seconds: cursor).display
        creationEnd = MediaTimestamp(seconds: after).display
        adding = true
    }

    private func createClip() {
        guard let begin = parseRelative(creationStart), let finish = parseRelative(creationEnd),
              begin.seconds < finish.seconds, range.length > 0 else {
            session.errorMessage = "请输入有效且递增的计时范围，并选择完整字符。"
            return
        }
        var command = EngineCommand(kind: "createKaraokeClip", id: cue.id)
        command.startIndex = range.location
        command.length = range.length
        command.start = begin
        command.end = finish
        if session.applySubtitleEdit(command, cue: cue) {
            selectedID = session.cue?.karaoke?.first { $0.range == range }?.id
        }
    }

    private func commitTiming(_ clip: SubtitleKaraokeClip) {
        let startChanged = start != relative(clip.start)
        let endChanged = end != relative(clip.end) && !usesDuration
        let begin = startChanged ? parseRelative(start) : nil
        let finish = endChanged ? parseRelative(end) : nil
        let newDuration = usesDuration ? MediaTimestamp.parse(duration) : nil
        guard (!startChanged || begin != nil), (!endChanged || finish != nil),
              usesDuration ? (newDuration?.seconds ?? 0) > 0 :
                  (begin?.seconds ?? clip.start.seconds - offset) < (finish?.seconds ?? clip.end.seconds - offset) else {
            session.errorMessage = "计时结束须晚于开始。"
            return
        }
        var command = EngineCommand(kind: "updateKaraokeClip", id: cue.id, karaokeClipId: clip.id)
        command.start = begin
        command.end = finish
        command.time = newDuration
        command.linked = linked
        session.applySubtitleEdit(command, cue: cue)
    }

    private func commitDelay() {
        guard let value = parseRelative(delay) else {
            session.errorMessage = "请输入有效的句前留白时间。"
            return
        }
        var command = EngineCommand(kind: "karaokeLeadingDelay", id: cue.id)
        command.start = value
        session.applySubtitleEdit(command, cue: cue)
    }

    private func nextClip(after clip: SubtitleKaraokeClip) -> SubtitleKaraokeClip? {
        clips.first { $0.startIndex == clip.startIndex + clip.length }
    }

    private func edit(_ kind: String, clip: SubtitleKaraokeClip) {
        session.applySubtitleEdit(EngineCommand(kind: kind, id: cue.id, karaokeClipId: clip.id), cue: cue)
    }
}
