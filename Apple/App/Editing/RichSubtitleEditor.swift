import SwiftUI

struct RichSubtitleEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue

    @State private var state = KaraokeEditingState.normal
    @State private var workspace = KaraokeEditorWorkspace()
    @State private var expanded = false

    var body: some View {
        RichSubtitleEditorSurface(session: session, cue: cue, state: $state, workspace: workspace) {
            expanded = true
        }
        .fullScreenCover(isPresented: $expanded) {
            NavigationStack {
                if let current = session.cue, current.id == cue.id {
                    RichSubtitleEditorSurface(session: session, cue: current, state: $state, workspace: workspace)
                        .navigationTitle("卡拉 OK")
                        .navigationBarTitleDisplayMode(.inline)
                        .toolbar {
                            ToolbarItem(placement: .confirmationAction) {
                                Button("收起") { expanded = false }
                            }
                        }
                }
            }
            .modifier(ToolbarToolTipOverlay())
        }
        .onChange(of: session.cue?.id) {
            expanded = false
            session.media.stopKaraokeAudition()
        }
        .onDisappear {
            if !expanded { session.media.stopKaraokeAudition() }
        }
    }
}

private struct RichSubtitleEditorSurface: View {
    let session: WorkbenchSession
    let cue: SubtitleCue
    @Binding var state: KaraokeEditingState
    let workspace: KaraokeEditorWorkspace
    var onExpand: (() -> Void)? = nil
    @State private var showingFonts = false
    @State private var showingProperties = false
    @State private var editingText = false

    private var text: String { session.draftText(for: cue) }
    private var selection: NSRange { session.richSelection(for: cue) }
    private var selectedText: Substring? { Range(selection, in: text).map { text[$0] } }
    private var projected: SubtitleCue { session.projectedCue(cue) }
    private var formatting: SubtitleAppearance {
        projected.formatting(at: selection, state: state, pending: session.insertionStyle(for: cue))
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                Picker("卡拉 OK 样式状态", selection: $state) {
                    ForEach(KaraokeEditingState.allCases) { Text(LocalizedStringKey($0.title)).tag($0) }
                }
                .pickerStyle(.segmented)
                .accessibilityIdentifier("subtitles.karaoke.visualState")
                if state != .normal { visualPresetMenu }
                VStack(alignment: .leading, spacing: 0) {
                    controls
                        .padding(.horizontal, 6)
                    Divider()
                    textEditor
                }
                .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 8))
                .overlay { RoundedRectangle(cornerRadius: 8).strokeBorder(WorkbenchTheme.separator).allowsHitTesting(false) }
                HStack {
                    Group {
                        if let selectedText, !selectedText.isEmpty {
                            Text("已选 \(selectedText.count) 个字符")
                        } else {
                            Text("无选区时，格式用于后续输入。")
                        }
                    }.foregroundStyle(.secondary)
                    Spacer(minLength: 4)
                    Button("全选") {
                        selectText(NSRange(text.startIndex..<text.endIndex, in: text))
                    }
                    .disabled(text.isEmpty || selection.length == text.utf16.count)
                    .accessibilityIdentifier("subtitles.rich.selectAll")
                    if session.richDrafts[cue.id] != nil || !text.utf16.elementsEqual(cue.text.utf16) {
                        Button("保存正文") { session.commitSubtitleDraft(cue) }
                    }
                }
                .font(.footnote)
                .buttonStyle(.borderless)
                Divider()
                KaraokeTimingEditor(session: session, cue: cue, workspace: workspace, onExpand: onExpand)
            }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .topLeading)
        }
        .scrollDismissesKeyboard(.interactively)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .sheet(isPresented: $showingFonts) {
            SubtitleFontPicker(family: formatting.fontFamily ?? cue.style?.fontFamily) {
                apply(SubtitleAppearance(fontFamily: $0))
            }
        }
        .sheet(isPresented: $showingProperties) {
            SubtitleFormattingSheet(style: formatting, includeTypesetting: state == .normal, apply: apply)
        }
    }

    private var textEditor: some View {
        TextKitSelectionEditor(
            value: Binding(get: { text }, set: { session.setDraftText($0, for: cue) }),
            selection: Binding(get: { selection }, set: selectText),
            spans: projected.inlineStyles ?? [],
            karaokeDefaults: projected.karaokeDefaults(for: state),
            karaokeSpans: projected.karaokeSpans(for: state),
            baseStyle: cue.style, fontScale: min(1, 20 / max(1, cue.style?.fontSize ?? 20)),
            onBegin: { editingText = true; selectText(selection) }, onEnd: { editingText = false },
            highlightSelection: !editingText, typingStyle: formatting,
            onEdit: { session.acceptSubtitleEdit($0, range: $1, selection: $2, cue: cue) }
        )
        .frame(height: 120)
        .padding(3)
    }

    private func selectText(_ range: NSRange) {
        session.setRichSelection(range, for: cue)
        if text.utf16.elementsEqual(cue.text.utf16) {
            workspace.follow(range, in: cue)
        }
    }

    private var controls: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 6) {
                if state == .normal {
                    emphasisTools
                    Divider().frame(height: 18)
                    fontButton.modifier(ToolbarToolTipSource(label: "字体"))
                    sizeMenu.modifier(ToolbarToolTipSource(label: "字号"))
                    Divider().frame(height: 18)
                }
                propertiesButton.modifier(ToolbarToolTipSource(label: "文字格式"))
                WorkbenchToolbarButton("清除格式", icon: "eraser") { apply(nil) }
            }
            .fixedSize(horizontal: true, vertical: false)
            HStack(spacing: 4) {
                if state == .normal { emphasisTools }
                Spacer(minLength: 0)
                Menu {
                    if state == .normal {
                        fontButton
                        sizeMenu
                    }
                    propertiesButton
                    clearButton
                } label: {
                    let design = WorkbenchDesign.shared
                    let size = design.metric("toolbarButtonSize")
                    Label("更多格式", systemImage: "ellipsis.circle")
                        .labelStyle(.iconOnly)
                        .font(.system(size: design.metric("toolbarButtonIconSize"), weight: .medium))
                        .foregroundStyle(.secondary)
                        .frame(width: size, height: size)
                }
                .accessibilityIdentifier("subtitles.rich.more")
                .modifier(ToolbarToolTipSource(label: "更多格式"))
            }
        }
        .font(.subheadline)
        .buttonStyle(.borderless)
        .frame(maxWidth: .infinity, minHeight: 44, alignment: .leading)
    }

    private var emphasisTools: some View {
        HStack(spacing: WorkbenchDesign.shared.metric("toolbarButtonSpacing")) {
            emphasisButton("粗体", icon: "bold", field: \.bold)
            emphasisButton("斜体", icon: "italic", field: \.italic)
            emphasisButton("下划线", icon: "underline", field: \.underline)
            emphasisButton("删除线", icon: "strikethrough", field: \.strikethrough)
        }
    }

    private func emphasisButton(_ title: LocalizedStringKey, icon: String,
                                field: WritableKeyPath<SubtitleAppearance, Bool?>) -> some View {
        let active = formatting[keyPath: field] == true
        return WorkbenchToolbarButton(title, icon: icon, selected: active) {
            var change = SubtitleAppearance()
            change[keyPath: field] = !active
            apply(change)
        }
        .accessibilityIdentifier("subtitles.rich.\(icon)")
    }

    private var fontButton: some View {
        Button { showingFonts = true } label: {
            Text(formatting.fontFamily ?? String(localized: "字体"))
                .lineLimit(1)
                .frame(maxWidth: 135)
        }
        .accessibilityLabel("字体")
        .accessibilityValue(formatting.fontFamily ?? "")
    }

    private var sizeMenu: some View {
        Menu {
            ForEach([16, 24, 32, 40, 48, 52, 64, 80, 96, 120], id: \.self) { size in
                Button("\(size)") { apply(SubtitleAppearance(fontSize: Double(size))) }
            }
            Divider()
            Button("自定字号…") { showingProperties = true }
        } label: {
            if let size = formatting.fontSize {
                Text("字号 \(size, specifier: "%g")")
            } else {
                Text("字号")
            }
        }
        .accessibilityIdentifier("subtitles.rich.fontSize")
    }

    private var propertiesButton: some View {
        Button { showingProperties = true } label: {
            Label("文字格式", systemImage: "slider.horizontal.3")
        }
        .accessibilityIdentifier("subtitles.rich.properties")
    }

    private var clearButton: some View {
        Button("清除格式", systemImage: "eraser") { apply(nil) }
    }

    private var visualPresetMenu: some View {
        let inherited: LocalizedStringKey = state == .active ? "默认高亮" : "继承正文"
        let presets = session.availableKaraokeStyles
        let hasOverride = selection.length == 0
            ? (session.insertionStyle(for: cue)?[state] ?? projected.rangeStyle(
                at: min(selection.location, max(0, text.utf16.count - 1)), state: state)).map { $0 != SubtitleAppearance() } ?? false
            : projected.karaokeSpans(for: state).contains {
                NSIntersectionRange(NSRange(location: $0.startIndex, length: $0.length), selection).length > 0
            }
        return Menu {
            Button(inherited) { applyVisualPreset(nil) }
            if let name = cue.karaokePresetName, let presetID = cue.karaokePresetId,
               !presets.contains(where: { $0.id.caseInsensitiveCompare(presetID) == .orderedSame ||
                       $0.id.caseInsensitiveCompare("project:" + presetID) == .orderedSame }) {
                Button(name) { applyVisualPreset("current") }
            }
            ForEach(presets) { preset in
                Button(preset.name) { applyVisualPreset(preset.id) }
            }
        } label: {
            HStack {
                Label("高亮样式预设", systemImage: "paintpalette")
                Spacer()
                if hasOverride {
                    Text("选区自定样式")
                } else if state == .active, let name = cue.karaokePresetName {
                    Text(verbatim: name)
                } else {
                    Text(inherited)
                }
                Image(systemName: "chevron.up.chevron.down").font(.caption2)
            }
            .font(.subheadline)
        }
        .accessibilityIdentifier("subtitles.karaoke.preset")
    }

    private func applyVisualPreset(_ id: String?) {
        if selection.length == 0 {
            do {
                let style = try id.map {
                    try session.engine().query(EngineCommand(kind: "subtitleInsertionPreset", id: cue.id, presetId: $0),
                                               as: SubtitleAppearance.self)
                }
                apply(style)
            } catch { session.show(error) }
            return
        }
        var command = EngineCommand(kind: "applyKaraokePreset", id: cue.id, presetId: id)
        command.karaokeState = state.rawValue
        command.startIndex = selection.location
        command.length = selection.length
        session.applySubtitleEdit(command, cue: cue)
    }

    private func apply(_ style: SubtitleAppearance?) {
        let range = selection
        guard Range(range, in: text) != nil else { return }
        if range.length == 0 {
            session.setInsertionStyle(style, state: state, for: cue)
            return
        }
        var command = EngineCommand(kind: "editSubtitleSpan", id: cue.id)
        command.startIndex = range.location
        command.length = range.length
        command.style = style
        if state != .normal { command.karaokeState = state.rawValue }
        session.applySubtitleEdit(command, cue: cue)
    }
}
