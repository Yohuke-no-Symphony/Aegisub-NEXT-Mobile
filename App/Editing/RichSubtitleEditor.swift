import SwiftUI

struct RichSubtitleEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue

    @State private var tint = Color.yellow

    private var selection: NSRange { session.richSelection(for: cue) }

    var body: some View {
        ViewThatFits(in: .vertical) {
            editor
            ScrollView { editor }
        }
        .padding(9)
    }

    private var editor: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("富文本").font(.subheadline.weight(.semibold))
                Spacer()
                if session.draftText(for: cue) != cue.text {
                    Button("保存正文") { _ = session.replaceText(session.draftText(for: cue), cue: cue) }
                        .font(.caption)
                }
            }
            TextKitSelectionEditor(
                value: Binding(
                    get: { session.draftText(for: cue) },
                    set: { session.setDraftText($0, for: cue) }
                ),
                selection: Binding(get: { selection }, set: { session.setRichSelection($0, for: cue) }),
                spans: cue.inlineStyles ?? []
            )
            .frame(minHeight: 72, idealHeight: 120, maxHeight: 140)
            Text(selection.length == 0 ? "在正文中选择需要调整的文字。" : "已选择 \(selectedCount) 个字符")
                .font(.caption)
                .foregroundStyle(.secondary)
            HStack {
                Button("粗体", systemImage: "bold") { apply(SubtitleAppearance(bold: true)) }
                Button("斜体", systemImage: "italic") { apply(SubtitleAppearance(italic: true)) }
                Button("下划线", systemImage: "underline") { apply(SubtitleAppearance(underline: true)) }
                Button("清除格式", systemImage: "eraser") { apply(nil) }
                Spacer(minLength: 3)
                ColorPicker("颜色", selection: $tint, supportsOpacity: false)
                    .labelsHidden()
                Button("应用颜色") { apply(SubtitleAppearance(colorHex: StyleColor.hex(tint))) }
                    .labelStyle(.titleOnly)
                    .font(.caption)
            }
            .labelStyle(.iconOnly)
            .buttonStyle(.borderless)
            .disabled(selection.length == 0)
        }
    }

    private var selectedCount: Int {
        let text = session.draftText(for: cue)
        return Range(selection, in: text).map { text[$0].count } ?? 0
    }

    private func apply(_ style: SubtitleAppearance?) {
        let text = session.draftText(for: cue)
        guard session.replaceText(text, cue: cue), let active = session.cue else { return }
        session.applyInlineStyle(style, selection: selection, cue: active)
    }
}
