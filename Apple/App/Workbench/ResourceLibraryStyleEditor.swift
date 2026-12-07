import SwiftUI

struct ResourceLibraryStyleEditor: View {
    let preset: SubtitleStylePreset?
    let back: () -> Void
    let save: (String, SubtitleAppearance) -> Void
    let delete: (String) -> Void
    @State private var name: String
    @State private var appearance: SubtitleAppearance
    @State private var showFormat = false
    @State private var confirmDelete = false
    @State private var confirmDiscard = false
    private let design = WorkbenchDesign.shared

    init(preset: SubtitleStylePreset?, back: @escaping () -> Void,
         save: @escaping (String, SubtitleAppearance) -> Void, delete: @escaping (String) -> Void) {
        self.preset = preset
        self.back = back
        self.save = save
        self.delete = delete
        _name = State(initialValue: preset?.name ?? "")
        _appearance = State(initialValue: preset?.style ?? SubtitleAppearance())
    }

    var body: some View {
        VStack(spacing: 0) {
            ResourceLibraryHeader(preset == nil ? "新建样式" : "编辑样式", back: true, close: returnToLibrary) {
                Button("保存") { save(cleanName, patch) }
                    .disabled(cleanName.isEmpty)
                    .accessibilityIdentifier("library.save")
            }
            ScrollView {
                VStack(alignment: .leading, spacing: design.metric("librarySpacing")) {
                    TextField("样式名称", text: $name)
                        .textFieldStyle(.roundedBorder)
                        .accessibilityIdentifier("library.name")
                    Button("文字格式", systemImage: "textformat") { showFormat = true }.buttonStyle(.bordered)
                    if preset != nil {
                        Button("删除样式", systemImage: "trash", role: .destructive) { confirmDelete = true }
                            .buttonStyle(.bordered)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(design.metric("librarySpacing"))
            }
        }
        .fullScreenCover(isPresented: $showFormat) {
            ResourceLibraryStyleFormat(appearance: appearance) { appearance = $0 }
        }
        .confirmationDialog("移除个人样式？", isPresented: $confirmDelete, titleVisibility: .visible) {
            Button("删除样式", role: .destructive) { if let preset { delete(preset.id) } }
            Button("取消", role: .cancel) {}
        }
        .confirmationDialog("放弃修改？", isPresented: $confirmDiscard, titleVisibility: .visible) {
            Button("放弃修改", role: .destructive, action: back)
            Button("取消", role: .cancel) {}
        }
    }

    private var cleanName: String { name.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var patch: SubtitleAppearance { appearance.changes(from: preset?.style ?? SubtitleAppearance()) }

    private func returnToLibrary() {
        if cleanName != (preset?.name ?? "") || patch != SubtitleAppearance() { confirmDiscard = true }
        else { back() }
    }
}

private struct ResourceLibraryStyleFormat: View {
    @Environment(\.dismiss) private var dismiss
    @State var appearance: SubtitleAppearance
    let apply: (SubtitleAppearance) -> Void

    var body: some View {
        VStack(spacing: 0) {
            ResourceLibraryHeader("文字格式", back: true, close: { dismiss() }) {
                Button("应用") {
                    apply(appearance)
                    dismiss()
                }
            }
            ScrollView {
                SubtitleStyleFields(appearance: $appearance)
                    .padding(WorkbenchDesign.shared.metric("librarySpacing"))
            }
            .scrollDismissesKeyboard(.interactively)
        }
        .background(WorkbenchTheme.canvas)
    }
}
