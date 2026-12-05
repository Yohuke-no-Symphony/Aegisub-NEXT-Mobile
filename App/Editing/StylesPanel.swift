import SwiftUI

struct StylesPanel: View {
    let session: WorkbenchSession
    let importStyles: () -> Void
    @SceneStorage("workbench.style-section") private var section = StyleSection.current
    @State private var name = ""
    @State private var showName = false
    @State private var removal: SubtitleStylePreset?

    var body: some View {
        VStack(spacing: 0) {
            Picker("样式功能", selection: $section) {
                ForEach(StyleSection.allCases) { entry in
                    Text(entry.title).tag(entry)
                }
            }
            .pickerStyle(.segmented)
            .padding(8)
            switch section {
            case .current:
                if let cue = session.cue {
                    CurrentStyleEditor(session: session, cue: cue) {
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
        .alert("存入样式库", isPresented: $showName) {
            TextField("样式名称", text: $name)
            Button("保存") {
                let clean = name.trimmingCharacters(in: .whitespacesAndNewlines)
                if let cue = session.cue, !clean.isEmpty {
                    session.saveStyle(clean, cue: cue)
                    section = .library
                }
            }
            Button("取消", role: .cancel) {}
        }
        .confirmationDialog("移除个人样式？", isPresented: Binding(
            get: { removal != nil }, set: { if !$0 { removal = nil } }
        ), presenting: removal) { preset in
            Button("移除 \(preset.name)", role: .destructive) { session.removeStyle(preset) }
        }
        .accessibilityIdentifier("styles.panel")
    }

    private var library: some View {
        VStack(spacing: 0) {
            PanelHeader(title: "样式库", icon: "textformat") {
                Button("导入样式", systemImage: "square.and.arrow.down", action: importStyles)
                    .font(.caption.weight(.medium))
                    .buttonStyle(.bordered)
                    .accessibilityIdentifier("styles.import")
            }
            ScrollView {
                let presets = session.availableStyles
                if presets.isEmpty {
                    ContentUnavailableView("暂无样式", systemImage: "textformat")
                } else {
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 133), spacing: 7)], spacing: 7) {
                        ForEach(presets) { preset in
                            LibraryCard(title: preset.name, detail: preset.style.heading,
                                        selected: session.cue?.style == preset.style) {
                                if let cue = session.cue {
                                    session.setStyle(preset.style, cue: cue)
                                }
                            } preview: {
                                Text(session.cue?.text.isEmpty == false ? session.cue?.text ?? "字幕" : "你好可爱啊")
                                    .font(.system(size: 19, weight: preset.style.bold == true ? .bold : .regular))
                                    .foregroundStyle(StyleColor.color(preset.style.colorHex))
                                    .lineLimit(1)
                                    .padding(4)
                            }
                            .disabled(session.cue == nil)
                            .accessibilityIdentifier("styles.card.\(preset.id)")
                            .contextMenu {
                                if !preset.id.hasPrefix("project:") {
                                    Button("移除个人样式", systemImage: "trash", role: .destructive) { removal = preset }
                                }
                            }
                        }
                    }
                    .padding(8)
                }
            }
        }
    }

    private var empty: some View {
        ContentUnavailableView("请选择字幕", systemImage: "captions.bubble",
                               description: Text("在时间线或字幕列表中选择一个片段。"))
            .frame(maxHeight: .infinity)
    }
}
