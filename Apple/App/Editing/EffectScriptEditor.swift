import SwiftUI

struct EffectScriptEditor: View {
    let draft: EffectScriptDraft
    let directory: URL
    let styles: [SubtitleStylePreset]
    let personalNames: [String]
    let back: () -> Void
    let save: (EffectScriptDraft) -> Void
    let delete: (String) -> Void
    @State private var title: String
    @State private var source: String
    @State private var sourceState = EffectScriptSourceState()
    @State private var confirmDelete = false
    @State private var confirmDiscard = false
    @State private var showCopyName = false
    @State private var copyName = ""
    @Environment(\.verticalSizeClass) private var verticalSizeClass
    private let design = WorkbenchDesign.shared

    init(draft: EffectScriptDraft, directory: URL, styles: [SubtitleStylePreset], personalNames: [String],
         back: @escaping () -> Void, save: @escaping (EffectScriptDraft) -> Void, delete: @escaping (String) -> Void) {
        self.draft = draft
        self.directory = directory
        self.styles = styles
        self.personalNames = personalNames
        self.back = back
        self.save = save
        self.delete = delete
        _title = State(initialValue: draft.title)
        _source = State(initialValue: draft.source)
    }

    var body: some View {
        GeometryReader { viewport in
            let wide = viewport.size.width >= design.metric("compactWidth")
                && verticalSizeClass != .compact
            VStack(spacing: 0) {
                ResourceLibraryHeader("特效脚本", back: true, close: returnToLibrary) {
                    Button(draft.isReadOnly ? "另存副本" : "保存", action: saveDraft)
                        .disabled(cleanTitle.isEmpty || source.isEmpty)
                        .accessibilityIdentifier("library.save")
                }
                if wide {
                    editorContent(wide: true)
                } else {
                    ScrollView {
                        editorContent(wide: false)
                    }
                    .scrollDismissesKeyboard(.interactively)
                }
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("library.editor")
        .alert("副本名称", isPresented: $showCopyName) {
            TextField("副本名称", text: $copyName)
            Button("保存") { save(with: copyName.trimmingCharacters(in: .whitespacesAndNewlines)) }
                .disabled(copyName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            Button("取消", role: .cancel) {}
        }
        .confirmationDialog("移除个人特效？", isPresented: $confirmDelete, titleVisibility: .visible) {
            Button("删除特效", role: .destructive) { if let id = draft.presetID { delete(id) } }
            Button("取消", role: .cancel) {}
        }
        .confirmationDialog("放弃修改？", isPresented: $confirmDiscard, titleVisibility: .visible) {
            Button("放弃修改", role: .destructive, action: back)
            Button("取消", role: .cancel) {}
        }
    }

    private func editorContent(wide: Bool) -> some View {
        let spacing = design.metric("librarySpacing")
        return VStack(alignment: .leading, spacing: spacing) {
            TextField("特效名称", text: $title)
                .textFieldStyle(.roundedBorder)
                .frame(minHeight: design.metric("libraryHeaderHeight"))
                .disabled(draft.isReadOnly)
                .accessibilityIdentifier("library.name")
            if wide {
                HStack(alignment: .top, spacing: spacing) {
                    code(expands: true)
                    ScrollView {
                        preview
                    }
                    .scrollDismissesKeyboard(.interactively)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            } else {
                code(expands: false)
                preview
            }
            if draft.presetID != nil {
                Button("删除特效", systemImage: "trash", role: .destructive) { confirmDelete = true }
                    .buttonStyle(.bordered)
            }
        }
        .padding(spacing)
    }

    private var preview: some View {
        EffectScriptPreview(directory: directory, source: source, styles: styles) {
            sourceState.reveal($0)
        }
    }

    private func code(expands: Bool) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("源码").font(.headline).accessibilityAddTraits(.isHeader)
            EffectScriptSourceInput(source: $source, readOnly: draft.isReadOnly, state: sourceState)
                .frame(minHeight: expands ? 0 : design.metric("libraryEditorHeight"),
                       maxHeight: expands ? .infinity : design.metric("libraryEditorHeight"))
                .clipShape(.rect(cornerRadius: design.metric("libraryRadius")))
            if !draft.isReadOnly {
                Button("代码提示", systemImage: "list.bullet", action: sourceState.requestCompletions)
                    .buttonStyle(.bordered)
                    .accessibilityIdentifier("library.show.completions")
                if !sourceState.completions.isEmpty {
                    completions
                } else if sourceState.showsEmptyHint {
                    Text("此处暂无代码提示")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private var completions: some View {
        ScrollViewReader { proxy in
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(Array(sourceState.completions.enumerated()), id: \.offset) { index, choice in
                        Button {
                            sourceState.accept(choice)
                        } label: {
                            VStack(alignment: .leading, spacing: 3) {
                                Text(verbatim: choice.label).font(.subheadline.monospaced())
                                Text(verbatim: choice.hintText).font(.caption).foregroundStyle(.secondary)
                            }
                            .padding(6)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .background(sourceState.selected == index ? WorkbenchTheme.accent.opacity(0.15) : .clear,
                                        in: .rect(cornerRadius: 4))
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .id(index)
                        .accessibilityAddTraits(sourceState.selected == index ? .isSelected : [])
                    }
                }
                .padding(4)
            }
            .frame(height: min(144, CGFloat(sourceState.completions.count) * 49))
            .background(WorkbenchTheme.panel, in: .rect(cornerRadius: design.metric("libraryRadius")))
            .onChange(of: sourceState.selected) { proxy.scrollTo(sourceState.selected, anchor: .center) }
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("library.completions")
    }

    private var cleanTitle: String { title.trimmingCharacters(in: .whitespacesAndNewlines) }

    private func saveDraft() {
        if draft.isReadOnly {
            let suffix = String(localized: "副本", locale: MobileSettings.shared.locale)
            let base = "\(cleanTitle) \(suffix)"
            let names = Set(personalNames.map { $0.uppercased() })
            copyName = base
            var index = 2
            while names.contains(copyName.uppercased()) {
                copyName = "\(base) \(index)"
                index += 1
            }
            showCopyName = true
        } else {
            save(with: cleanTitle)
        }
    }

    private func save(with name: String) {
        var current = draft
        current.title = name
        current.source = source
        save(current)
    }

    private func returnToLibrary() {
        if cleanTitle == draft.title && source.utf16.elementsEqual(draft.source.utf16) { back() }
        else { confirmDiscard = true }
    }
}
