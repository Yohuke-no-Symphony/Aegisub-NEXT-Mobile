import SwiftUI
import UniformTypeIdentifiers

struct WorkbenchView: View {
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.horizontalSizeClass) private var horizontalSizeClass
    @SceneStorage("workbench.window-id") private var windowID = ""
    @SceneStorage("workbench.layout") private var storedLayout: Data?
    @SceneStorage("workbench.phone-tab") private var storedTab = WorkbenchPanel.timeline.rawValue
    @AppStorage("workbench.presets") private var storedPresets: Data?

    @State private var session = WorkbenchSession()
    @State private var layout = DockNode.standard
    @State private var phoneTab = WorkbenchPanel.timeline
    @State private var namedLayouts: [DockPreset] = []
    @State private var sheet: WorkbenchSheet?
    @State private var importer = ImportAction.project
    @State private var showingImporter = false
    @State private var showingProjectExporter = false
    @State private var projectExport: WorkbenchDocument?
    @State private var initialized = false
    @State private var pendingSwitch: ProjectSwitch?

    var body: some View {
        GeometryReader { geometry in
            let compact = UIDevice.current.userInterfaceIdiom == .phone || horizontalSizeClass == .compact
                || geometry.size.width < 670 || geometry.size.height < 390
            VStack(spacing: 0) {
                header(compact: compact)
                Divider().overlay(WorkbenchTheme.separator)
                if compact {
                    phoneLayout(size: geometry.size)
                } else {
                    DockSurface(node: layout, root: $layout, content: panel)
                        .padding(10)
                }
            }
        }
        .background(WorkbenchTheme.canvas)
        .tint(WorkbenchTheme.accent)
        .onChange(of: layout) { _, next in
            if initialized { storedLayout = try? JSONEncoder().encode(next) }
        }
        .onChange(of: namedLayouts) { _, next in
            if initialized { storedPresets = try? JSONEncoder().encode(next) }
        }
        .onChange(of: phoneTab) { _, next in storedTab = next.rawValue }
        .onChange(of: scenePhase) { _, phase in
            if phase != .active { session.flushRecovery() }
        }
        .task {
            ensureWindowID()
            if !initialized {
                if let storedLayout, let decoded = try? JSONDecoder().decode(DockNode.self, from: storedLayout) {
                    layout = decoded
                }
                if let storedPresets, let decoded = try? JSONDecoder().decode([DockPreset].self, from: storedPresets) {
                    namedLayouts = decoded
                }
                phoneTab = WorkbenchPanel(rawValue: storedTab) ?? .timeline
                initialized = true
            }
            await session.begin(windowID: windowID)
        }
        .onOpenURL { url in
            Task {
                ensureWindowID()
                await session.begin(windowID: windowID)
                switchProject(.open(url))
            }
        }
        .fileImporter(
            isPresented: $showingImporter,
            allowedContentTypes: importer.types
        ) { result in
            let action = importer
            Task {
                switch result {
                case .success(let url):
                    switch action {
                    case .project: switchProject(.open(url))
                    case .media: await session.openMedia(url)
                    case .styles: session.importStyles(url)
                    }
                case .failure(let error):
                    session.show(error)
                }
            }
        }
        .fileExporter(
            isPresented: $showingProjectExporter, document: projectExport,
            contentType: WorkbenchDocument.projectType, defaultFilename: session.title
        ) { result in
            switch result {
            case .success(let url): session.setSavedURL(url)
            case .failure(let error): session.show(error)
            }
            projectExport = nil
        }
        .sheet(item: $sheet) { sheet in
            switch sheet {
            case .layouts: LayoutPresetsView(root: $layout, presets: $namedLayouts)
            case .export: ExportPanel(session: session)
            }
        }
        .confirmationDialog("放弃当前工程的未保存修改？", isPresented: Binding(
            get: { pendingSwitch != nil }, set: { if !$0 { pendingSwitch = nil } }
        ), titleVisibility: .visible, presenting: pendingSwitch) { request in
            Button("放弃修改", role: .destructive) { performSwitch(request) }
            Button("取消", role: .cancel) {}
        }
        .alert("AegiNext", isPresented: Binding(
            get: { session.errorMessage != nil },
            set: { if !$0 { session.errorMessage = nil } }
        )) {
            Button("好", role: .cancel) { session.errorMessage = nil }
        } message: {
            Text(session.errorMessage ?? "")
        }
    }

    private func header(compact: Bool) -> some View {
        HStack(spacing: compact ? 8 : 12) {
            Menu {
                Button("新建工程", systemImage: "doc.badge.plus") {
                    switchProject(.fresh)
                }
                Button("打开工程", systemImage: "folder") { showImport(.project) }
                if session.media.sourceURL != nil || session.snapshot?.media != nil {
                    Button("重新连接媒体", systemImage: "link") { showImport(.media) }
                } else {
                    Button("打开媒体", systemImage: "video") { showImport(.media) }
                }
                Divider()
                Button("保存", systemImage: "square.and.arrow.down") { save() }
                    .keyboardShortcut("s")
                Button("另存为", systemImage: "doc.on.doc") { save(asNew: true) }
                    .keyboardShortcut("s", modifiers: [.command, .shift])
            } label: {
                HStack(spacing: 8) {
                    Image(systemName: "film.stack")
                        .font(.system(size: 18, weight: .semibold))
                        .foregroundStyle(WorkbenchTheme.accent)
                        .frame(width: 36, height: 35)
                        .background(WorkbenchTheme.accent.opacity(0.1), in: .rect(cornerRadius: 8))
                    VStack(alignment: .leading, spacing: 2) {
                        Text(session.title).font(.headline).lineLimit(1)
                        Text(projectStatus)
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                    }
                }
            }
            .menuStyle(.borderlessButton)
            .accessibilityLabel("工程")
            .accessibilityIdentifier("workbench.project")

            Spacer(minLength: 4)

            Button("撤销", systemImage: "arrow.uturn.backward", action: session.undo)
                .labelStyle(.iconOnly)
                .disabled(session.snapshot?.canUndo != true)
                .keyboardShortcut("z")
            if !compact {
                Button("重做", systemImage: "arrow.uturn.forward", action: session.redo)
                    .labelStyle(.iconOnly)
                    .disabled(session.snapshot?.canRedo != true)
                    .keyboardShortcut("z", modifiers: [.command, .shift])
                Button("布局", systemImage: "rectangle.split.2x1") { sheet = .layouts }
                    .buttonStyle(.bordered)
                    .accessibilityIdentifier("workbench.layouts")
            }
            Button {
                sheet = .export
            } label: {
                if compact {
                    Image(systemName: "square.and.arrow.up")
                } else {
                    Label("导出", systemImage: "square.and.arrow.up")
                }
            }
            .buttonStyle(.borderedProminent)
            .foregroundStyle(WorkbenchTheme.canvas)
            .accessibilityLabel("导出")
            .accessibilityIdentifier("workbench.export")
        }
        .buttonStyle(.borderless)
        .padding(.horizontal, compact ? 10 : 14)
        .frame(minHeight: 61)
        .background(WorkbenchTheme.panel)
    }

    private var projectStatus: String {
        if session.recoveryDate != nil { return "已恢复未保存的修改" }
        if session.media.sourceURL != nil { return "AegiNext 工程 · \(SessionDuration.format(session.media.duration))" }
        return "AegiNext 工程"
    }

    private func phoneLayout(size: CGSize) -> some View {
        let previewHeight = max(112, min(size.width * 0.58 + 43, size.height * 0.38))
        return VStack(spacing: 0) {
            PreviewPanel(session: session, compact: true)
                .frame(height: previewHeight)
            Divider().overlay(WorkbenchTheme.separator)
            panel(phoneTab)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .padding(7)
                .background(WorkbenchTheme.panel)
            Divider().overlay(WorkbenchTheme.separator)
            HStack(spacing: 4) {
                ForEach(WorkbenchPanel.phonePanels) { entry in
                    Button {
                        phoneTab = entry
                    } label: {
                        VStack(spacing: 3) {
                            Image(systemName: entry.icon).font(.subheadline.weight(.medium))
                            Text(entry.title).font(.caption2).lineLimit(1)
                        }
                        .foregroundStyle(phoneTab == entry ? WorkbenchTheme.accent : Color.secondary)
                        .frame(maxWidth: .infinity, minHeight: 45)
                        .background(
                            phoneTab == entry ? WorkbenchTheme.accent.opacity(0.12) : Color.clear,
                            in: RoundedRectangle(cornerRadius: 8)
                        )
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("phone.\(entry.rawValue)")
                    .accessibilityAddTraits(phoneTab == entry ? .isSelected : [])
                }
            }
            .padding(.horizontal, 7)
            .padding(.vertical, 4)
            .background(WorkbenchTheme.inset)
        }
    }

    private func panel(_ entry: WorkbenchPanel) -> AnyView {
        switch entry {
        case .preview: AnyView(PreviewPanel(session: session))
        case .timeline: AnyView(TimelinePanel(session: session))
        case .subtitles: AnyView(SubtitlesPanel(session: session))
        case .styles: AnyView(StylesPanel(session: session) { showImport(.styles) })
        case .effects: AnyView(EffectsPanel(session: session))
        case .more:
            AnyView(
                List {
                    Button("打开工程", systemImage: "folder") { showImport(.project) }
                    Button("打开或重新连接媒体", systemImage: "link") { showImport(.media) }
                    Button("保存工程", systemImage: "square.and.arrow.down") { save() }
                    Button("字幕和视频压制", systemImage: "square.and.arrow.up") { sheet = .export }
                    if let source = session.media.sourceURL {
                        LabeledContent("媒体", value: source.lastPathComponent)
                    }
                }
                .scrollContentBackground(.hidden)
            )
        }
    }

    private func showImport(_ action: ImportAction) {
        importer = action
        showingImporter = true
    }

    private func ensureWindowID() {
        if windowID.isEmpty { windowID = UUID().uuidString }
    }

    private func switchProject(_ request: ProjectSwitch) {
        if session.containsUnsavedWork {
            pendingSwitch = request
        } else {
            performSwitch(request)
        }
    }

    private func performSwitch(_ request: ProjectSwitch) {
        pendingSwitch = nil
        Task {
            switch request {
            case .fresh: await session.resetProject()
            case .open(let url): await session.openProject(url)
            }
        }
    }

    private func save(asNew: Bool = false) {
        do {
            if !asNew, session.projectURL != nil {
                try session.saveToOriginal()
            } else {
                projectExport = WorkbenchDocument(bytes: try session.bytes())
                showingProjectExporter = true
            }
        } catch {
            session.show(error)
        }
    }
}
