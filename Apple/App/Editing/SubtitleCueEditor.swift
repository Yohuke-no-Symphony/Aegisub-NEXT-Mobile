import SwiftUI

struct SubtitleCueEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue
    let index: Int
    let selected: Bool
    let editing: Bool
    let focus: Bool
    let multiSelect: Bool
    let showTimes: Bool
    let showDuration: Bool
    let wide: Bool
    let tag: SubtitleColorTag?
    let select: () -> Void
    let beginEditing: () -> Void
    let endEditing: () -> Void
    let advance: () -> Void
    let timingFocusChanged: (Bool) -> Void

    @State private var textSelection = NSRange(location: 0, length: 0)
    @FocusState private var timingFocus: TimingField?

    private enum TimingField: Hashable { case start, end }

    var body: some View {
        let rowLayout = wide ? AnyLayout(HStackLayout(alignment: .center, spacing: 7)) :
            AnyLayout(VStackLayout(alignment: .leading, spacing: 3))
        HStack(alignment: .top, spacing: 6) {
            selectionButton
                .padding(.top, 3)
            rowLayout {
                metadata
                textEditor
            }
        }
        .padding(.horizontal, 9)
        .padding(.vertical, 4)
        .frame(minHeight: 36)
        .background(selected ? WorkbenchTheme.accent.opacity(0.12) : .clear)
        .overlay(alignment: .leading) {
            if selected { Rectangle().fill(WorkbenchTheme.accent).frame(width: 2) }
        }
        .accessibilityElement(children: .contain)
        .accessibilityAddTraits(selected ? .isSelected : [])
        .accessibilityIdentifier("subtitles.row.\(cue.id)")
        .onChange(of: timingFocus) { old, next in
            timingFocusChanged(next != nil)
            if next != nil, !selected { select() }
            if old != nil, next == nil { applyTiming() }
        }
        .onDisappear {
            if timingFocus != nil { timingFocusChanged(false) }
        }
    }

    private var selectionButton: some View {
        Button(action: select) {
            VStack(spacing: 3) {
                if multiSelect {
                    Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                } else {
                    Text(String(format: "%02d", index))
                }
                if let tag {
                    Circle().fill(StyleColor.color(tag.colorHex)).frame(width: 7, height: 7)
                        .accessibilityLabel(tag.name)
                }
            }
            .font(.caption.monospacedDigit())
            .foregroundStyle(selected ? WorkbenchTheme.accent : .secondary)
            .frame(minWidth: 28, minHeight: 24)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel("第 \(index) 条字幕")
    }

    private var metadata: some View {
        HStack(spacing: 5) {
            Text(cue.subtitleType)
                .font(.caption2)
                .accessibilityLabel("类型 \(cue.subtitleType)")
            if showTimes {
                timing("起点", key: \.start, field: .start)
                timing("终点", key: \.end, field: .end)
            }
            if showDuration {
                Text(String(format: "%.3f s", cue.subtitleDuration))
                    .accessibilityLabel("时长 \(cue.subtitleDuration) 秒")
            }
        }
        .font(.caption2.monospacedDigit())
        .foregroundStyle(.secondary)
        .fixedSize(horizontal: true, vertical: false)
    }

    @ViewBuilder
    private var textEditor: some View {
        if editing {
            subtitleLabel.hidden()
                .overlay {
                    TextKitSelectionEditor(
                        value: Binding(get: { session.draftText(for: cue) }, set: { session.setDraftText($0, for: cue) }),
                        selection: $textSelection, isInline: true,
                        accessibilityID: "subtitles.text", onEnd: endEditing, onAdvance: advance, requestFocus: focus,
                        onEdit: { session.acceptSubtitleEdit($0, range: $1, selection: $2, cue: cue, inline: true) }
                    )
                }
        } else {
            Button(action: beginEditing) {
                subtitleLabel
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel("编辑字幕正文")
            .accessibilityValue(session.draftText(for: cue))
        }
    }

    private var subtitleLabel: some View {
        let text = session.draftText(for: cue)
        return Text(text.isEmpty ? "空字幕" : text)
            .font(.subheadline)
            .foregroundStyle(text.isEmpty ? .secondary : .primary)
            .lineLimit(3)
            .padding(.horizontal, TextKitSelectionEditor.inlineTextInsets.left)
            .padding(.vertical, TextKitSelectionEditor.inlineTextInsets.top)
            .frame(maxWidth: .infinity, minHeight: 28, alignment: .leading)
    }

    private func timing(_ label: String, key: WritableKeyPath<CueTimingDraft, String>, field: TimingField) -> some View {
        let value = Binding {
            session.timingDraft(for: cue)[keyPath: key]
        } set: { input in
            var draft = session.timingDraft(for: cue)
            draft[keyPath: key] = input
            session.setTimingDraft(draft, for: cue)
        }
        return TextField(label, text: value)
            .focused($timingFocus, equals: field)
            .accessibilityLabel(label)
            .keyboardType(.numbersAndPunctuation)
            .frame(width: 74)
            .padding(3)
            .background(timingFocus == field ? WorkbenchTheme.inset : .clear, in: RoundedRectangle(cornerRadius: 4))
            .disabled(multiSelect)
            .onSubmit { timingFocus = nil }
    }

    private func applyTiming() {
        let draft = session.timingDraft(for: cue)
        guard draft.start != cue.start.display || draft.end != cue.end.display else { return }
        guard let begin = draft.start == cue.start.display ? cue.start : MediaTimestamp.parse(draft.start),
              let finish = draft.end == cue.end.display ? cue.end : MediaTimestamp.parse(draft.end) else {
            session.errorMessage = "请输入有效的时间，例如 00:03.250。"
            return
        }
        session.updateTiming(cue: cue, start: begin, end: finish)
    }
}
