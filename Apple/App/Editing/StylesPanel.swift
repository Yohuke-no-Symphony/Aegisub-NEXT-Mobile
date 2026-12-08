import SwiftUI

struct StylesPanel: View {
    let session: WorkbenchSession
    let importStyles: () -> Void
    @SceneStorage("workbench.style-section") private var previousSection = StyleSection.current
    private var section: StyleSection {
        get { MobileSettings.shared.value("StylePanelSection")?.text.flatMap(StyleSection.init(rawValue:)) ?? previousSection }
        nonmutating set { MobileSettings.shared.set("StylePanelSection", .string(newValue.rawValue)) }
    }
    private var sectionSelection: Binding<StyleSection> {
        Binding(get: { section }, set: { section = $0 })
    }
    @State private var name = ""
    @State private var showName = false
    @State private var selectedPresetID: String?

    var body: some View {
        VStack(spacing: 0) {
            Picker("样式功能", selection: sectionSelection) {
                ForEach(StyleSection.allCases) { entry in
                    Text(entry.title).tag(entry)
                        .accessibilityIdentifier(entry == .library ? "styles.library" : "")
                }
            }
            .pickerStyle(.segmented)
            .padding(8)
            switch section {
            case .current:
                if let cue = session.cue {
                    CurrentStyleEditor(session: session, cue: cue) {
                        selectedPresetID = nil
                        section = .library
                    } onSavePreset: {
                        name = ""
                        showName = true
                    }
                    .id(cue.id)
                } else {
                    empty
                }
            case .library: library
            case .rich:
                if let cue = session.cue {
                    RichSubtitleEditor(session: session, cue: cue).id(cue.id)
                } else {
                    empty
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .onAppear {
            if MobileSettings.shared.value("StylePanelSection") == nil, previousSection != .current {
                section = previousSection
            }
        }
        .alert("存入样式库", isPresented: $showName) {
            TextField("样式名称", text: $name)
            Button("保存") {
                let clean = name.trimmingCharacters(in: .whitespacesAndNewlines)
                guard let cue = session.cue, !clean.isEmpty else { return }
                let existing = Set(session.availableStyles.map(\.id))
                if session.saveStyle(clean, cue: cue) {
                    selectedPresetID = session.availableStyles.first { !existing.contains($0.id) }?.id
                    section = .library
                }
            }
            .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            Button("取消", role: .cancel) {}
        }
        .onChange(of: session.cue?.id) { _, _ in selectedPresetID = nil }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("styles.panel")
    }

    private var selectedPreset: SubtitleStylePreset? {
        let presets = session.availableStyles
        if let selectedPresetID, let preset = presets.first(where: { $0.id == selectedPresetID }) {
            return preset
        }
        guard let cue = session.cue else { return nil }
        return presets.first { $0.name == cue.styleName && $0.style == cue.style }
            ?? presets.first { $0.style == cue.style }
    }

    private var library: some View {
        VStack(spacing: 0) {
            ViewThatFits(in: .horizontal) {
                HStack { importButton; Spacer(); applyButton }
                VStack(alignment: .leading, spacing: 4) { importButton; applyButton }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .background(WorkbenchTheme.inset)
            Divider()
            if session.availableStyles.isEmpty {
                ContentUnavailableView("暂无样式", systemImage: "textformat")
            } else {
                ScrollView {
                    VStack(alignment: .leading, spacing: 14) {
                        presetGroup("工程样式", presets: session.availableStyles.filter { $0.id.hasPrefix("project:") })
                        presetGroup("个人样式", presets: session.availableStyles.filter { !$0.id.hasPrefix("project:") })
                    }
                    .padding(10)
                }
            }
        }
    }

    private var importButton: some View {
        Button("导入样式", systemImage: "square.and.arrow.down", action: importStyles)
            .buttonStyle(.bordered)
            .accessibilityIdentifier("styles.import")
    }

    private var applyButton: some View {
        Button("应用样式", systemImage: "checkmark") {
            guard let cue = session.cue, let preset = selectedPreset else { return }
            if session.applyStylePreset(preset, cue: cue) { section = .current }
        }
        .buttonStyle(.borderedProminent)
        .disabled(session.cue == nil || selectedPreset == nil)
        .accessibilityIdentifier("styles.applyPreset")
    }

    @ViewBuilder
    private func presetGroup(_ title: LocalizedStringKey, presets: [SubtitleStylePreset]) -> some View {
        if !presets.isEmpty {
            let selectedID = selectedPreset?.id
            VStack(alignment: .leading, spacing: 7) {
                Text(title).font(.subheadline.weight(.semibold)).accessibilityAddTraits(.isHeader)
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 133), spacing: 7)], spacing: 7) {
                    ForEach(presets) { preset in
                        LibraryCard(title: preset.name, detail: preset.style.heading,
                                    selected: selectedID == preset.id) {
                            selectedPresetID = preset.id
                        } preview: {
                            presetPreview(preset.style)
                        }
                        .accessibilityIdentifier("styles.card.\(preset.id)")
                    }
                }
            }
        }
    }

    private func presetPreview(_ style: SubtitleAppearance) -> some View {
        let font = style.fontFamily.map { Font.custom($0, size: 19) } ?? .system(size: 19)
        let sample = session.cue.map { session.draftText(for: $0) }.flatMap { $0.isEmpty ? nil : $0 }
        return Text(verbatim: sample ?? String(localized: "字幕", locale: MobileSettings.shared.locale))
            .font(font)
            .bold(style.bold == true)
            .italic(style.italic == true)
            .underline(style.underline == true)
            .strikethrough(style.strikethrough == true)
            .foregroundStyle(StyleColor.color(style.colorHex))
            .shadow(color: StyleColor.color(style.outlineColorHex ?? "#000000"), radius: style.outlineWidth == 0 ? 0 : 1)
            .lineLimit(1)
            .padding(4)
            .frame(maxWidth: .infinity, minHeight: 46)
            .background(Color(white: 0.20), in: .rect(cornerRadius: 6))
            .accessibilityHidden(true)
    }

    private var empty: some View {
        ContentUnavailableView("请选择字幕", systemImage: "captions.bubble",
                               description: Text("在时间线或字幕列表中选择一个片段。"))
            .frame(maxHeight: .infinity)
    }
}
