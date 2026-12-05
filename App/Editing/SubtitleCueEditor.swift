import SwiftUI

struct SubtitleCueEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack {
                Text("字幕内容").font(.caption).foregroundStyle(.secondary)
                Spacer()
                if session.draftText(for: cue) != cue.text {
                    Button("保存字幕") {
                        _ = session.replaceText(session.draftText(for: cue), cue: cue)
                    }
                    .font(.caption.weight(.semibold))
                    .accessibilityIdentifier("subtitles.commit")
                }
            }
            TextField("字幕内容", text: Binding(
                get: { session.draftText(for: cue) },
                set: { session.setDraftText($0, for: cue) }
            ), axis: .vertical)
            .lineLimit(1...3)
            .textFieldStyle(.roundedBorder)
            .accessibilityIdentifier("subtitles.text")
            HStack(spacing: 8) {
                timing("起点", value: time(\.start))
                timing("终点", value: time(\.end))
                Button("应用时间", systemImage: "checkmark.circle") { applyTiming() }
                    .labelStyle(.iconOnly)
                    .disabled(session.timingDraft(for: cue).start == cue.start.display &&
                              session.timingDraft(for: cue).end == cue.end.display)
            }
        }
        .padding(9)
        .background(WorkbenchTheme.inset)
    }

    private func time(_ key: WritableKeyPath<CueTimingDraft, String>) -> Binding<String> {
        Binding {
            session.timingDraft(for: cue)[keyPath: key]
        } set: { input in
            var value = session.timingDraft(for: cue)
            value[keyPath: key] = input
            session.setTimingDraft(value, for: cue)
        }
    }

    private func timing(_ label: LocalizedStringKey, value: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label).foregroundStyle(.secondary).font(.caption2)
            TextField(label, text: value)
                .font(.system(.caption, design: .monospaced))
                .textFieldStyle(.roundedBorder)
                .keyboardType(.numbersAndPunctuation)
                .onSubmit(applyTiming)
        }
    }

    private func applyTiming() {
        let draft = session.timingDraft(for: cue)
        guard let begin = MediaTimestamp.parse(draft.start), let finish = MediaTimestamp.parse(draft.end) else {
            session.errorMessage = "请输入有效的时间，例如 00:03.250。"
            return
        }
        session.updateTiming(cue: cue, start: begin, end: finish)
    }

}
