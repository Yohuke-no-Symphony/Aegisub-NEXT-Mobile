import SwiftUI

struct EffectLibraryImportReview: View {
    let preview: EffectLibraryImportPreview
    let cancel: () -> Void
    let confirm: (String, [Int: EffectLibraryImportDecision]) -> Void
    private let files: [[EffectLibraryImportRow]]
    @State private var decisions: [Int: EffectLibraryImportDecision]
    private let design = WorkbenchDesign.shared

    init(preview: EffectLibraryImportPreview, cancel: @escaping () -> Void,
         confirm: @escaping (String, [Int: EffectLibraryImportDecision]) -> Void) {
        self.preview = preview
        self.cancel = cancel
        self.confirm = confirm
        files = Dictionary(grouping: preview.rows, by: \.sourceName).values.sorted {
            ($0.first?.index ?? 0) < ($1.first?.index ?? 0)
        }
        _decisions = State(initialValue: Dictionary(uniqueKeysWithValues: preview.rows.map { ($0.index, $0.decision) }))
    }

    var body: some View {
        LazyVStack(alignment: .leading, spacing: design.metric("librarySpacing")) {
            Text("导入预览").font(.headline).accessibilityAddTraits(.isHeader)
            if preview.rows.isEmpty { Text("暂无可导入资源").foregroundStyle(.secondary) }
            ForEach(files.indices, id: \.self) { index in
                if let source = files[index].first?.sourceName {
                    Text(verbatim: source).font(.headline).accessibilityAddTraits(.isHeader)
                    ForEach(files[index]) { row in rowView(row) }
                }
            }
            HStack {
                Button("取消", action: cancel).buttonStyle(.bordered)
                Button("确认导入") { confirm(preview.id, decisions) }
                    .buttonStyle(.borderedProminent)
                    .accessibilityIdentifier("library.import.confirm")
                    .disabled(!decisions.values.contains(where: { $0 != .skip }))
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("library.review")
    }

    private func rowView(_ row: EffectLibraryImportRow) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack {
                Label(row.name, systemImage: row.kind == .voice ? "waveform" : row.kind == .style ? "paintbrush" : "wand.and.stars")
                    .font(.body.weight(.medium))
                    .lineLimit(2)
                Spacer(minLength: 0)
                Text(status(for: row))
                    .font(.caption)
                    .foregroundStyle(row.status == .conflict ? WorkbenchTheme.warning : .secondary)
            }
            if let reason = reason(for: row) {
                Text(reason).font(.caption).foregroundStyle(.secondary)
            }
            if !row.conflictingNames.isEmpty {
                Text(verbatim: row.conflictingNames.joined(separator: " · ")).font(.caption).foregroundStyle(.secondary)
            }
            if let previous = row.previousDslId, let id = row.dslId, previous != id {
                Text(verbatim: "\(previous) → \(id)").font(.caption.monospaced())
            }
            if row.includesFonts { Text("携带字体").font(.caption).foregroundStyle(.secondary) }
            ForEach(row.diagnostics.indices, id: \.self) { index in
                let diagnostic = row.diagnostics[index]
                Text(verbatim: [diagnostic.line.map(String.init), EffectLibraryText.localized(diagnostic.message)].compactMap { $0 }.joined(separator: " · "))
                    .font(.caption)
                    .foregroundStyle(WorkbenchTheme.warning)
            }
            if row.kind == .exportPreset { Text("压制预设").font(.caption) }
            if row.kind == .voice {
                HStack {
                    Text("声样")
                    Text(verbatim: String(row.voiceSampleCount ?? 0))
                    Text("声纹模型")
                    Text(verbatim: String(row.voiceModelCount ?? 0))
                }.font(.caption)
            }
            if row.canImport || row.canReplace || row.canMergeProfile == true || row.canImportAsNewVersion == true {
                Picker("导入操作", selection: decision(for: row)) {
                    if row.canImport { Text("导入").tag(EffectLibraryImportDecision.import) }
                    if row.canReplace { Text("替换").tag(EffectLibraryImportDecision.replace) }
                    if row.canMergeProfile == true { Text("合并角色资料").tag(EffectLibraryImportDecision.mergeProfile) }
                    if row.canImportAsNewVersion == true { Text("导入为新版本").tag(EffectLibraryImportDecision.asNewVersion) }
                    Text("跳过").tag(EffectLibraryImportDecision.skip)
                }
                .pickerStyle(.segmented)
            }
        }
        .padding(design.metric("librarySpacing"))
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(WorkbenchTheme.panel, in: .rect(cornerRadius: design.metric("libraryRadius")))
    }

    private func status(for row: EffectLibraryImportRow) -> LocalizedStringKey {
        switch row.status {
        case .new: "新增资源"
        case .identical: "相同"
        case .conflict: "冲突"
        }
    }

    private func reason(for row: EffectLibraryImportRow) -> LocalizedStringKey? {
        switch row.conflictReason.uppercased() {
        case "DIFFERENT_CONTENT": "库中已有内容不同的同名或同标识资源。"
        case "MULTIPLE_TARGETS": "此项与多个库资源冲突。"
        case "MULTIPLE_INPUT_VERSIONS": "同一资源有多个输入版本。"
        case "BUILTIN_READ_ONLY": "内置脚本只读。"
        case "VOICE_MODEL_ID": "声纹模型标识冲突，请选择导入为新版本或跳过。"
        default: nil
        }
    }

    private func decision(for row: EffectLibraryImportRow) -> Binding<EffectLibraryImportDecision> {
        Binding {
            decisions[row.index] ?? row.decision
        } set: { value in
            if value != .skip, let group = row.conflictGroupId {
                for item in preview.rows where item.index != row.index && item.conflictGroupId == group {
                    decisions[item.index] = .skip
                }
            }
            decisions[row.index] = value
        }
    }
}
