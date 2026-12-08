import SwiftUI

struct ResourceLibraryStyleEditor: View {
    let preset: SubtitleStylePreset?
    let directory: URL
    let back: () -> Void
    let save: (String, SubtitleAppearance) -> Void
    let delete: (String) -> Void
    @State private var name: String
    @State private var appearance: SubtitleAppearance
    @State private var confirmDelete = false
    @State private var confirmDiscard = false
    private let design = WorkbenchDesign.shared

    init(preset: SubtitleStylePreset?, directory: URL, back: @escaping () -> Void,
         save: @escaping (String, SubtitleAppearance) -> Void, delete: @escaping (String) -> Void) {
        self.preset = preset
        self.directory = directory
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
            GeometryReader { viewport in
                let spacing = design.metric("librarySpacing")
                let previewHeight = viewport.size.height * design.metric("stylePreviewHeightFraction")
                let width = max(0, min(viewport.size.width - 2 * spacing,
                                       design.metric("stylePreviewMaxWidth"), previewHeight * 16 / 9))
                VStack(spacing: 0) {
                    ResourceLibraryStylePreview(directory: directory, presetID: preset?.id, style: patch, width: width)
                        .padding(.top, spacing)
                    ScrollView {
                        fields
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .padding(spacing)
                    }
                    .scrollDismissesKeyboard(.interactively)
                }
            }
        }
        .modifier(ToolbarToolTipOverlay())
        .confirmationDialog("移除个人样式？", isPresented: $confirmDelete, titleVisibility: .visible) {
            Button("删除样式", role: .destructive) { if let preset { delete(preset.id) } }
            Button("取消", role: .cancel) {}
        }
        .confirmationDialog("放弃修改？", isPresented: $confirmDiscard, titleVisibility: .visible) {
            Button("放弃修改", role: .destructive, action: back)
            Button("取消", role: .cancel) {}
        }
    }

    private var fields: some View {
        VStack(alignment: .leading, spacing: design.metric("librarySpacing")) {
            TextField("样式名称", text: $name)
                .textFieldStyle(.roundedBorder)
                .accessibilityIdentifier("library.name")
            Text("文字格式")
                .font(.headline)
                .accessibilityAddTraits(.isHeader)
                .accessibilityIdentifier("library.style.format")
            SubtitleStyleFields(appearance: $appearance)
            if preset != nil {
                Button("删除样式", systemImage: "trash", role: .destructive) { confirmDelete = true }
                    .buttonStyle(.bordered)
            }
        }
    }

    private var cleanName: String { name.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var patch: SubtitleAppearance { appearance.changes(from: preset?.style ?? SubtitleAppearance()) }

    private func returnToLibrary() {
        if cleanName != (preset?.name ?? "") || patch != SubtitleAppearance() { confirmDiscard = true }
        else { back() }
    }
}
