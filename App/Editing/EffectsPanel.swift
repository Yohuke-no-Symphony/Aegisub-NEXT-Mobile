import SwiftUI

struct EffectsPanel: View {
    let session: WorkbenchSession
    @SceneStorage("workbench.effect-section") private var section = EffectSection.editing
    @State private var selectedEffect: String?
    @State private var draft: EffectScriptDraft?
    @State private var removal: SubtitleEffectPreset?

    var body: some View {
        VStack(spacing: 0) {
            Picker("特效功能", selection: $section) {
                ForEach(EffectSection.allCases) { entry in
                    Text(entry.title).tag(entry)
                }
            }
            .pickerStyle(.segmented)
            .padding(8)
            if section == .library {
                library
            } else {
                editing
            }
        }
        .sheet(item: $draft) { draft in
            EffectScriptEditor(session: session, draft: draft)
        }
        .confirmationDialog("移除个人特效？", isPresented: Binding(
            get: { removal != nil }, set: { if !$0 { removal = nil } }
        ), presenting: removal) { preset in
            Button("移除 \(preset.name)", role: .destructive) { session.removeEffectPreset(preset) }
        }
        .onChange(of: session.cueID) { _, _ in selectedEffect = nil }
        .accessibilityIdentifier("workbench.effects")
    }

    private var library: some View {
        VStack(spacing: 0) {
            PanelHeader(title: "特效库", icon: "sparkles") {
                Button("新建脚本", systemImage: "plus") {
                    draft = EffectScriptDraft(title: "", source: "")
                }
                .buttonStyle(.bordered)
                .font(.caption.weight(.medium))
            }
            ScrollView {
                let presets = session.availableEffects
                if presets.isEmpty {
                    ContentUnavailableView("暂无特效", systemImage: "sparkles")
                } else {
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 133), spacing: 7)], spacing: 7) {
                        ForEach(presets) { preset in
                            LibraryCard(title: preset.name, detail: "特效脚本",
                                        selected: effect?.name == preset.name) {
                                choose(preset)
                            } preview: {
                                Image(systemName: "wand.and.stars")
                                    .foregroundStyle(WorkbenchTheme.accent)
                            }
                            .accessibilityIdentifier("effects.card.\(preset.id)")
                            .contextMenu {
                                Button("查看脚本", systemImage: "doc.text") {
                                    draft = EffectScriptDraft(title: preset.name, source: preset.source)
                                }
                                if !preset.id.hasPrefix("project:") && !preset.id.hasPrefix("builtin:") {
                                    Button("移除个人特效", systemImage: "trash", role: .destructive) { removal = preset }
                                }
                            }
                            .accessibilityAction(named: Text("查看脚本")) {
                                draft = EffectScriptDraft(title: preset.name, source: preset.source)
                            }
                        }
                    }
                    .padding(8)
                }
            }
        }
    }

    private var editing: some View {
        VStack(spacing: 0) {
            PanelHeader(title: "片段特效", icon: "sparkles") {
                if let cue = session.cue {
                    Menu {
                        ForEach(cue.effects ?? []) { item in
                            Button(item.name, systemImage: item.id == effect?.id ? "checkmark" : "sparkles") {
                                selectedEffect = item.id
                            }
                        }
                    } label: {
                        Text(effect?.name ?? "片段特效")
                            .font(.caption)
                    }
                }
            }
            if let cue = session.cue, let effect {
                EffectInstanceEditor(session: session, cue: cue, effect: effect)
                    .id(effect.id)
            } else {
                ContentUnavailableView {
                    Label(session.cue == nil ? "请选择字幕" : "当前片段没有特效", systemImage: "sparkles")
                } actions: {
                    Button("打开特效库") { section = .library }
                }
            }
        }
    }

    private var effect: SubtitleEffect? {
        let effects = session.cue?.effects ?? []
        return effects.first { $0.id == selectedEffect } ?? effects.first
    }

    private func choose(_ preset: SubtitleEffectPreset) {
        guard let cue = session.cue else {
            session.errorMessage = "请先选择要应用特效的字幕。"
            return
        }
        if let existing = cue.effects?.first(where: { $0.name == preset.name && $0.source == preset.source }) {
            selectedEffect = existing.id
        } else {
            session.applyEffect(preset, cue: cue)
            selectedEffect = session.cue?.effects?.last { $0.name == preset.name && $0.source == preset.source }?.id
        }
    }
}
