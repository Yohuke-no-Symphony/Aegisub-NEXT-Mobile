import SwiftUI

struct LayoutPresetsView: View {
    @Environment(\.dismiss) private var dismiss
    @Binding var root: DockNode
    @Binding var presets: [DockPreset]
    @State private var name = ""

    var body: some View {
        NavigationStack {
            List {
                Section("内置布局") {
                    Button("标准", systemImage: "rectangle.split.2x1") { apply(.standard) }
                    Button("打轴", systemImage: "timeline.selection") { apply(timing) }
                    Button("特效", systemImage: "sparkles") { apply(effects) }
                }
                Section("个人布局") {
                    ForEach(presets) { preset in
                        Button(preset.name, systemImage: "rectangle.3.group") { apply(preset.root) }
                    }
                    .onDelete { presets.remove(atOffsets: $0) }
                    HStack {
                        TextField("布局名称", text: $name)
                        Button("保存当前布局") {
                            let title = name.trimmingCharacters(in: .whitespacesAndNewlines)
                            guard !title.isEmpty else { return }
                            if let index = presets.firstIndex(where: { $0.name == title }) {
                                presets[index].root = root
                            } else {
                                presets.append(DockPreset(name: title, root: root))
                            }
                            name = ""
                        }
                        .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                    }
                }
                Section("恢复隐藏的面板") {
                    ForEach(WorkbenchPanel.allCases.filter { !root.panels.contains($0) }) { panel in
                        Menu {
                            ForEach(root.groups, id: \.self) { group in
                                if let target = root.group(group) {
                                    Menu(target.labelPanel.title) {
                                        ForEach(DockPlacement.allCases) { position in
                                            Button(position.title) {
                                                root = root.docking(panel, at: group, placement: position)
                                            }
                                        }
                                    }
                                }
                            }
                        } label: {
                            Label(panel.title, systemImage: panel.icon)
                        }
                    }
                }
            }
            .navigationTitle("工作台布局")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("完成") { dismiss() }
                }
            }
        }
    }

    private var timing: DockNode {
        let standard = DockNode.standard
        return standard.resizing(standard.id, ratio: 0.46)
    }

    private var effects: DockNode {
        let group = DockNode.tabs(id: UUID(), panels: [.subtitles, .styles, .effects], active: .effects)
        let upper = DockNode.split(id: UUID(), axis: .horizontal, ratio: 0.48, first: .panel(.preview), second: group)
        return .split(id: UUID(), axis: .vertical, ratio: 0.66, first: upper, second: .panel(.timeline))
    }

    private func apply(_ layout: DockNode) {
        root = layout
        dismiss()
    }
}
