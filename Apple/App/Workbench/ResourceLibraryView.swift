import SwiftUI

struct ResourceLibraryView: View {
    @Environment(\.dismiss) private var dismiss
    let session: WorkbenchSession
    @State private var store: EffectLibrarySession
    @State private var page: ResourceLibraryPage
    @State private var detail: Detail?
    @State private var library: EffectLibraryState?
    @State private var review: EffectLibraryImportPreview?
    @State private var exportFile: ExportedEffectLibrary?
    @State private var exportSaved = false
    @State private var status: LocalizedStringKey?
    @State private var error: String?
    @State private var busy = false
    @State private var showingImporter = false
    private let design = WorkbenchDesign.shared

    private enum Detail {
        case style(SubtitleStylePreset?)
        case script(EffectScriptDraft)
        case export
    }

    init(session: WorkbenchSession, route: ResourceLibraryRoute) {
        self.session = session
        _store = State(initialValue: EffectLibrarySession(directory: session.libraryDirectory))
        _page = State(initialValue: route.page)
        _detail = State(initialValue: route.script.map(Detail.script))
    }

    var body: some View {
        VStack(spacing: 0) {
            if let detail {
                details(detail)
            } else {
                overview
            }
        }
        .background(WorkbenchTheme.canvas)
        .disabled(busy)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("library.screen")
        .parityBounds("parity.library")
        .interactiveDismissDisabled(busy)
        .task {
            await load()
        }
        .onChange(of: page) { previous, _ in
            if previous == .voices {
                Task { await load() }
            }
        }
        .fileImporter(isPresented: $showingImporter, allowedContentTypes: EffectLibraryFileType.importTypes,
                      allowsMultipleSelection: true, onCompletion: handleImport)
        .sheet(item: $exportFile) { package in
            EffectLibraryDocumentExporter(package: package) { saved in
                exportFile = nil
                if saved { exportSaved = true }
            }
        }
        .alert("资源库", isPresented: Binding(get: { error != nil }, set: { if !$0 { error = nil } })) {
            Button("好", role: .cancel) { error = nil }
        } message: {
            Text(verbatim: EffectLibraryText.localized(error ?? ""))
        }
    }

    private var overview: some View {
        VStack(spacing: 0) {
            ResourceLibraryHeader("资源库", back: false, close: { dismiss() })
            HStack(spacing: 2) {
                ForEach(ResourceLibraryPage.allCases) { tab in
                    Button {
                        page = tab
                    } label: {
                        Text(tab.title)
                            .font(.subheadline.weight(.medium))
                            .lineLimit(2).minimumScaleFactor(0.8)
                            .frame(maxWidth: .infinity, minHeight: design.metric("libraryTabHeight"))
                            .background(page == tab ? design.color("segmentedSelection") : .clear,
                                        in: .rect(cornerRadius: design.metric("libraryRadius")))
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier(tab.accessibilityID)
                    .accessibilityAddTraits(page == tab ? .isSelected : [])
                }
            }
            .padding(2)
            .background(design.color("segmentedControl"), in: .rect(cornerRadius: design.metric("libraryRadius")))
            .padding(design.metric("librarySpacing"))
            ScrollView {
                LazyVStack(alignment: .leading, spacing: design.metric("librarySpacing")) {
                    if let status { Text(status).foregroundStyle(.secondary) }
                    switch page {
                    case .styles: styles
                    case .effects: effects
                    case .voices:
                        VoiceLibraryView(session: session, store: store, exportFile: $exportFile, busy: $busy, error: $error) {
                            page = .transfer
                            if review == nil { showingImporter = true }
                        }
                        .id(library?.revision)
                    case .videoPresets:
                        VideoPresetSettingsPanel { await load() }
                    case .transfer: transfer
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding([.horizontal, .bottom], design.metric("librarySpacing"))
            }
            .refreshable { await load() }
        }
    }

    @ViewBuilder
    private var styles: some View {
        ResourceLibraryAction("新建样式") { detail = .style(nil) }
            .accessibilityIdentifier("library.new.style")
            .disabled(library == nil)
        let styles = library?.stylePresets ?? []
        if busy && library == nil {
            loadingRows
        } else if styles.isEmpty {
            if library != nil { Text("暂无样式").foregroundStyle(.secondary) }
        } else {
            Text("个人样式").font(.headline).accessibilityAddTraits(.isHeader)
            ForEach(styles) { row in
                libraryRow(row.name, comment: row.style.fontFamily ?? "", symbol: "paintbrush", identifier: "library.style.\(row.id)") {
                    detail = .style(row)
                }
            }
        }
    }

    @ViewBuilder
    private var effects: some View {
        ResourceLibraryAction("新建脚本") { detail = .script(EffectScriptDraft()) }
            .accessibilityIdentifier("library.new.effect")
            .disabled(library == nil)
        if let library {
            scriptSection("个人特效", scripts: library.personalEffects)
            scriptSection("内置特效", scripts: library.builtInEffects)
        } else if busy {
            loadingRows
        }
    }

    @ViewBuilder
    private func scriptSection(_ title: LocalizedStringKey, scripts: [SubtitleEffectPreset]) -> some View {
        Text(title).font(.headline).accessibilityAddTraits(.isHeader)
        if scripts.isEmpty { Text("暂无特效").foregroundStyle(.secondary) }
        ForEach(scripts) { row in
            let identifier = row.id == "builtin:fade-in" ? "library.builtin.fadein" : "library.effect.\(row.id)"
            libraryRow(row.name, comment: "", symbol: "wand.and.stars", identifier: identifier) {
                detail = .script(EffectScriptDraft(preset: row))
            }
        }
    }

    @ViewBuilder
    private var transfer: some View {
        HStack(spacing: design.metric("librarySpacing")) {
            ResourceLibraryAction("导入文件", fillsWidth: true) { showingImporter = true }
                .accessibilityIdentifier("library.import")
                .disabled(review != nil)
            ResourceLibraryAction("导出资源包", fillsWidth: true) {
                exportSaved = false
                detail = .export
            }
            .accessibilityIdentifier("library.export")
            .disabled(library == nil)
        }
        if let review {
            EffectLibraryImportReview(preview: review, cancel: cancelImport, confirm: confirmImport)
                .id(review.id)
        } else if busy {
            loadingRows
        }
    }

    private var loadingRows: some View {
        ForEach(0..<3) { _ in
            HStack(spacing: design.metric("librarySpacing")) {
                RoundedRectangle(cornerRadius: 4)
                    .frame(width: 20, height: 20)
                Capsule()
                    .frame(width: design.metric("libraryPlaceholderTextWidth"),
                           height: design.metric("libraryPlaceholderTextHeight"))
                Spacer(minLength: 0)
            }
            .foregroundStyle(design.color("separator"))
            .padding(.horizontal, design.metric("librarySpacing"))
            .frame(minHeight: design.metric("libraryHeaderHeight"))
            .background(WorkbenchTheme.panel, in: .rect(cornerRadius: design.metric("libraryRadius")))
            .accessibilityHidden(true)
        }
    }

    @ViewBuilder
    private func details(_ detail: Detail) -> some View {
        switch detail {
        case .style(let style):
            ResourceLibraryStyleEditor(preset: style, directory: session.libraryDirectory, back: back, save: { name, patch in
                perform {
                    acceptChange(try await store.saveStyle(id: style?.id, name: name, changes: patch))
                    back()
                }
            }, delete: { id in delete(id, kind: .style) })
        case .script(let draft):
            EffectScriptEditor(draft: draft, directory: session.libraryDirectory, styles: library?.stylePresets ?? [],
                               personalNames: library?.personalEffects.map(\.name) ?? [], back: back, save: { draft in
                perform {
                    let updated = try await store.saveScript(id: draft.presetID, name: draft.title, source: draft.source,
                                                             copy: draft.isReadOnly)
                    acceptChange(updated)
                    back()
                }
            }, delete: { id in delete(id, kind: .effect) }).id(draft.id)
        case .export:
            if let library {
                EffectLibraryExportSelection(library: library, saved: exportSaved, back: back, save: export)
            }
        }
    }

    private func libraryRow(_ title: String, comment: String, symbol: String, identifier: String,
                            action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: design.metric("librarySpacing")) {
                Image(systemName: symbol)
                    .frame(width: 20, height: 22)
                    .foregroundStyle(WorkbenchTheme.accent)
                Text(verbatim: title).lineLimit(1)
                Spacer(minLength: 0)
                if !comment.isEmpty {
                    Text(verbatim: comment).font(.footnote).foregroundStyle(.secondary).lineLimit(1)
                        .frame(maxWidth: 120, alignment: .trailing)
                }
                Image(systemName: "chevron.right").font(.caption).foregroundStyle(.secondary)
            }
            .padding(.horizontal, design.metric("librarySpacing"))
            .frame(minHeight: design.metric("libraryHeaderHeight"))
            .background(WorkbenchTheme.panel, in: .rect(cornerRadius: design.metric("libraryRadius")))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier(identifier)
    }

    private func back() {
        detail = nil
    }

    private func handleImport(_ result: Result<[URL], Error>) {
        switch result {
        case .success(let files) where !files.isEmpty:
            perform {
                let plan = try await store.prepareImport(files)
                status = nil
                review = plan
            }
        case .success: break
        case .failure(let issue as CocoaError) where issue.code == .userCancelled: break
        case .failure(let issue): error = issue.localizedDescription
        }
    }

    private func confirmImport(_ id: String, decisions: [Int: EffectLibraryImportDecision]) {
        perform {
            let result = try await store.commitImport(id, decisions: decisions)
            switch result.status {
            case .committed:
                let hasVoices = review?.rows.contains { $0.kind == .voice && decisions[$0.index] != .skip } == true
                review = nil
                if let updated = result.library { acceptChange(updated) }
                if hasVoices {
                    let roles = try await store.voices(VoiceRequest(kind: "voices", summary: true))
                    session.media.koumori.speech.roles = roles.voices.map(SpeechIdentity.init)
                }
                try MobileSettings.shared.refreshVideoPresets()
                status = "导入完成"
            case .stale:
                status = "资源库已更新，请重新确认导入。"
                review = result.preview
                library = try await store.read()
            }
        }
    }

    private func cancelImport() {
        perform {
            defer {
                review = nil
                status = nil
            }
            try await store.discardImport()
        }
    }

    private func export(styles: [String], effects: [String], presets: [String], includeFonts: Bool, revision: String, presetsOnly: Bool) {
        exportSaved = false
        perform {
            do {
                exportFile = try await store.export(styleIDs: styles, effectIDs: effects,
                                                     includeFonts: includeFonts, revision: revision, presetIDs: presets, presetsOnly: presetsOnly)
            } catch {
                if let current = try? await store.read() { library = current }
                throw error
            }
        }
    }

    private func delete(_ id: String, kind: EffectLibraryItemKind) {
        perform {
            acceptChange(try await store.delete(id, kind: kind))
            back()
        }
    }

    private func acceptChange(_ state: EffectLibraryState) {
        library = state
        do { try session.refreshEffectLibrary() }
        catch { self.error = error.localizedDescription }
    }

    private func load() async {
        guard !busy else { return }
        busy = true
        defer { busy = false }
        do {
            try MobileSettings.shared.refreshVideoPresets()
            let state = try await store.read()
            try Task.checkCancellation()
            library = state
            if case .script(let draft) = detail, let id = draft.presetID {
                if let preset = state.personalEffects.first(where: { $0.id == id }) {
                    if draft.source != preset.source || draft.title != preset.name {
                        detail = .script(EffectScriptDraft(preset: preset))
                    }
                } else {
                    detail = nil
                    status = "个人资源已不存在。"
                }
            }
            ProjectFontRegistry.registerLibrary(session.libraryDirectory)
        } catch is CancellationError {
            return
        } catch {
            self.error = error.localizedDescription
        }
    }

    private func perform(_ operation: @escaping () async throws -> Void) {
        guard !busy else { return }
        busy = true
        Task {
            defer { busy = false }
            do { try await operation() }
            catch is CancellationError {}
            catch { self.error = error.localizedDescription }
        }
    }
}
