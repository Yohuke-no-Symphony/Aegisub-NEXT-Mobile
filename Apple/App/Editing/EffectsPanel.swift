import SwiftUI

struct EffectsPanel: View {
    let session: WorkbenchSession
    let importEffects: () -> Void
    let editScript: (EffectScriptDraft) -> Void
    @SceneStorage("workbench.effect-section") private var previousSection = EffectSection.editing
    private var section: EffectSection {
        get { MobileSettings.shared.value("EffectPanelSection")?.text.flatMap(EffectSection.init(rawValue:)) ?? previousSection }
        nonmutating set { MobileSettings.shared.set("EffectPanelSection", .string(newValue.rawValue)) }
    }
    private var sectionSelection: Binding<EffectSection> {
        Binding(get: { section }, set: { section = $0 })
    }
    @State private var selectedEffect: String?
    @State private var selectedPresetID: String?

    var body: some View {
        VStack(spacing: 0) {
            Picker("特效功能", selection: sectionSelection) {
                ForEach(EffectSection.allCases) { entry in
                    Text(entry.title).tag(entry)
                        .accessibilityIdentifier(entry == .library ? "effects.library" : "")
                }
            }
            .pickerStyle(.segmented)
            .padding(8)
            switch section {
            case .library: library
            case .editing: editing
            case .canvas: SceneGraphicPanel(session: session)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .onAppear {
            if MobileSettings.shared.value("EffectPanelSection") == nil, previousSection != .editing {
                section = previousSection
            }
        }
        .onChange(of: session.selectedSceneLayerID) { _, _ in selectedEffect = nil }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("workbench.effects")
    }

    private var library: some View {
        let presets = session.availableEffects
        let selected = presets.first { $0.id == selectedPresetID }
        return ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                ViewThatFits(in: .horizontal) {
                    HStack { libraryActions(selected) }.fixedSize(horizontal: true, vertical: false)
                    VStack(alignment: .leading) { libraryActions(selected) }
                }
                if presets.isEmpty {
                    ContentUnavailableView("暂无特效", systemImage: "sparkles")
                } else {
                    presetGroup("工程特效", presets.filter { $0.id.hasPrefix("project:") })
                    presetGroup("个人特效", presets.filter { !$0.id.hasPrefix("builtin:") && !$0.id.hasPrefix("project:") })
                    presetGroup("内置特效", presets.filter { $0.id.hasPrefix("builtin:") })
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(12)
        }
    }

    @ViewBuilder
    private func libraryActions(_ preset: SubtitleEffectPreset?) -> some View {
        Button("应用到片段", systemImage: "plus") {
            if let preset { apply(preset) }
        }
        .buttonStyle(.borderedProminent)
        .disabled(preset == nil || session.selectedSceneClip == nil)
        .accessibilityIdentifier("effects.apply")
        Button("新建脚本", systemImage: "square.and.pencil") {
            editScript(EffectScriptDraft())
        }
        .buttonStyle(.bordered)
        Button("导入特效", systemImage: "square.and.arrow.down", action: importEffects)
            .buttonStyle(.bordered)
            .accessibilityIdentifier("effects.import")
    }

    @ViewBuilder
    private func presetGroup(_ title: LocalizedStringKey, _ presets: [SubtitleEffectPreset]) -> some View {
        if !presets.isEmpty {
            VStack(alignment: .leading, spacing: 7) {
                Text(title).font(.subheadline.weight(.semibold))
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 132), spacing: 8)], spacing: 8) {
                    ForEach(presets) { preset in
                        LibraryCard(title: preset.name, detail: "", selected: selectedPresetID == preset.id) {
                            selectedPresetID = preset.id
                        } preview: {
                            Image(systemName: "wand.and.stars").foregroundStyle(WorkbenchTheme.accent)
                        }
                        .accessibilityIdentifier("effects.card.\(preset.id)")
                        .contextMenu {
                            Button("查看脚本", systemImage: "doc.text") { openScript(preset) }
                        }
                        .accessibilityAction(named: Text("查看脚本")) { openScript(preset) }
                    }
                }
            }
        }
    }

    @ViewBuilder
    private var editing: some View {
        if let clip = session.selectedSceneClip {
            let cueText = session.cue?.text ?? ""
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    HStack(spacing: 8) {
                        Label(cueText.isEmpty ? clip.name : cueText,
                              systemImage: clip.subtitleId == nil ? "square.on.square" : "captions.bubble")
                            .lineLimit(1)
                            .font(.headline)
                        Spacer(minLength: 4)
                        Button("打开特效库", systemImage: "plus") { section = .library }
                            .labelStyle(.iconOnly)
                            .buttonStyle(.bordered)
                    }
                    if !effects.isEmpty {
                        LabeledContent("编辑对象") {
                            Picker("编辑对象", selection: Binding(
                                get: { effect?.id }, set: { selectedEffect = $0 }
                            )) {
                                Text("片段属性").tag(String?.none)
                                Section("片段特效") {
                                    ForEach(effects) { item in Text(item.name).tag(Optional(item.id)) }
                                }
                            }
                            .labelsHidden()
                            .pickerStyle(.menu)
                            .accessibilityIdentifier("effects.target")
                        }
                        .font(.subheadline)
                    }
                    Divider()
                    if let effect {
                        EffectInstanceEditor(session: session, clip: clip, effect: effect).id(effect.id)
                    } else {
                        SceneAnimationPanel(session: session) { selectedEffect = $0 }.id(clip.id)
                    }
                }
                .padding(12)
            }
        } else {
            ContentUnavailableView("请选择片段", systemImage: "sparkles",
                                   description: Text("在时间线或字幕列表中选择一个片段。"))
        }
    }

    private var effects: [SubtitleEffect] {
        session.selectedSceneClip?.effects ?? session.cue?.effects ?? []
    }

    private var effect: SubtitleEffect? { effects.first { $0.id == selectedEffect } }

    private func openScript(_ preset: SubtitleEffectPreset) {
        editScript(EffectScriptDraft(preset: preset))
    }

    private func apply(_ preset: SubtitleEffectPreset) {
        guard let layerID = session.selectedSceneLayerID else { return }
        if !effects.contains(where: { $0.name == preset.name && $0.source == preset.source }) {
            session.applyEffect(preset, layerID: layerID)
        }
        if let instance = effects.first(where: { $0.name == preset.name && $0.source == preset.source }) {
            selectedEffect = instance.id
            section = .editing
        }
    }
}
