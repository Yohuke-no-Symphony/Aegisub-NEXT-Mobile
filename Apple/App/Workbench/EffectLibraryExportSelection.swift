import SwiftUI

struct EffectLibraryExportSelection: View {
    let library: EffectLibraryState
    let saved: Bool
    let back: () -> Void
    let save: ([String], [String], [String], Bool, String, Bool) -> Void
    @State private var styleIDs = Set<String>()
    @State private var scriptIDs = Set<String>()
    @State private var presetIDs = Set<String>()
    @State private var wantsFonts = true
    private let design = WorkbenchDesign.shared

    var body: some View {
        VStack(spacing: 0) {
            ResourceLibraryHeader("导出资源包", back: true, close: back)
            ScrollView {
                VStack(alignment: .leading, spacing: design.metric("librarySpacing")) {
                    HStack {
                        ResourceLibraryAction("全选") {
                            styleIDs = Set(library.stylePresets.map(\.id))
                            presetIDs = Set((library.exportPresets ?? []).map(\.id))
                            scriptIDs = Set(library.personalEffects.map(\.id))
                        }
                        .accessibilityIdentifier("library.export.all")
                        .disabled(library.stylePresets.isEmpty && library.personalEffects.isEmpty && (library.exportPresets ?? []).isEmpty)
                        ResourceLibraryAction("全不选") {
                            styleIDs.removeAll()
                            scriptIDs.removeAll()
                            presetIDs.removeAll()
                        }
                        .disabled(isEmpty)
                    }
                    ResourceLibraryAction("保存资源包", fillsWidth: true, prominent: true) {
                        save(library.stylePresets.map(\.id).filter { styleIDs.contains($0) },
                             library.personalEffects.map(\.id).filter { scriptIDs.contains($0) },
                             Array(presetIDs), includesFonts, library.revision, false)
                    }
                    .accessibilityIdentifier("library.export.save")
                    .disabled(isEmpty)
                    if !presetIDs.isEmpty {
                        ResourceLibraryAction("单独导出压制预设", fillsWidth: true) { save([], [], Array(presetIDs), false, library.revision, true) }
                            .accessibilityIdentifier("library.export.presets")
                    }
                    section("个人样式") {
                        if library.stylePresets.isEmpty { Text("暂无资源").foregroundStyle(.secondary) }
                        ForEach(library.stylePresets) { row in
                            checkBox(text: row.name, selection: selection(row.id, in: $styleIDs))
                        }
                    }
                    section("个人特效") {
                        if library.personalEffects.isEmpty { Text("暂无资源").foregroundStyle(.secondary) }
                        ForEach(library.personalEffects) { row in
                            checkBox(text: row.name, selection: selection(row.id, in: $scriptIDs))
                        }
                    }
                    section("压制预设") {
                        if (library.exportPresets ?? []).isEmpty { Text("暂无资源").foregroundStyle(.secondary) }
                        ForEach(library.exportPresets ?? []) { row in
                            checkBox(text: row.name, selection: selection(row.id, in: $presetIDs))
                        }
                    }
                    checkBox(text: String(localized: "携带字体", locale: MobileSettings.shared.locale),
                             selection: Binding(get: { includesFonts }, set: { wantsFonts = $0 }))
                        .disabled(styleIDs.isEmpty || !missingFamilies.isEmpty)
                    if !missingFamilies.isEmpty {
                        let caption = String(localized: "缺少库内字体", locale: MobileSettings.shared.locale)
                        Text(verbatim: caption + " · " + missingFamilies.joined(separator: ", "))
                            .font(.footnote)
                            .foregroundStyle(WorkbenchTheme.warning)
                    }
                    if saved { Text("资源包已保存").foregroundStyle(.secondary) }
                }
                .padding(design.metric("librarySpacing"))
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("library.export.selection")
        .onChange(of: library.revision) {
            styleIDs.formIntersection(library.stylePresets.map(\.id))
            presetIDs.formIntersection((library.exportPresets ?? []).map(\.id))
            scriptIDs.formIntersection(library.personalEffects.map(\.id))
        }
    }

    private var isEmpty: Bool { styleIDs.isEmpty && scriptIDs.isEmpty && presetIDs.isEmpty }

    private var includesFonts: Bool { !styleIDs.isEmpty && missingFamilies.isEmpty && wantsFonts }

    private var missingFamilies: [String] {
        let available = Set(library.fontFamilies.map { $0.uppercased() })
        let families = library.stylePresets.filter { styleIDs.contains($0.id) }
            .map { $0.style.fontFamily ?? "sans-serif" }
        var seen = Set<String>()
        return families.filter { !available.contains($0.uppercased()) && seen.insert($0.uppercased()).inserted }
    }

    private func checkBox(text: String, selection: Binding<Bool>) -> some View {
        Button {
            selection.wrappedValue.toggle()
        } label: {
            HStack {
                Image(systemName: selection.wrappedValue ? "checkmark.square.fill" : "square")
                    .foregroundStyle(selection.wrappedValue ? WorkbenchTheme.accent : .secondary)
                Text(verbatim: text)
                Spacer(minLength: 0)
            }
            .frame(minHeight: design.metric("libraryHeaderHeight"))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(selection.wrappedValue ? .isSelected : [])
    }

    private func selection(_ id: String, in set: Binding<Set<String>>) -> Binding<Bool> {
        Binding {
            set.wrappedValue.contains(id)
        } set: { active in
            if active { set.wrappedValue.insert(id) }
            else { set.wrappedValue.remove(id) }
        }
    }

    private func section<Content: View>(_ title: LocalizedStringKey, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: design.metric("librarySpacing")) {
            Text(title).font(.headline).accessibilityAddTraits(.isHeader)
            content()
        }
        .padding(design.metric("librarySpacing"))
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(WorkbenchTheme.panel, in: .rect(cornerRadius: design.metric("libraryRadius")))
    }
}
