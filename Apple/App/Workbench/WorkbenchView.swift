import SwiftUI
import UniformTypeIdentifiers

struct WorkbenchView: View {
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.horizontalSizeClass) private var horizontalSizeClass
    @Environment(\.verticalSizeClass) private var verticalSizeClass
    @SceneStorage("workbench.window-id") private var windowID = ""
    @SceneStorage("workbench.layout") private var storedLayout: Data?
    @SceneStorage("workbench.phone-tab") private var storedTab = WorkbenchPanel.timeline.rawValue
    @AppStorage("workbench.presets") private var storedPresets: Data?

    @State private var session = WorkbenchSession(recentProjects: .shared)
    @State private var showingWelcome = true
    @State private var switchingProject = false
    @State private var keyboardPresentation = WorkbenchKeyboardPresentation()
    @State private var keyboard = WorkbenchKeyboardInteraction()
    private let settings = MobileSettings.shared
    private let tasks = MobileTaskCenter.shared
    private let design = WorkbenchDesign.shared
    @State private var layout = DockNode.standard
    @State private var phoneTab = WorkbenchPanel.timeline
    @State private var phoneTimeline = TimelineTabState()
    @State private var namedLayouts: [DockPreset] = []
    @State private var sheet: WorkbenchSheet?
    @State private var resourceLibrary: ResourceLibraryRoute?
    @State private var importer = ImportAction.project
    @State private var showingImporter = false
    @State private var saveDestination: ProjectSaveDestination?
    @State private var mediaRelink: MediaRelinkRequest?
    @State private var subtitleImportReview: SubtitleImportReview?
    @State private var projectMerge: ProjectMergeSelection?
    @State private var mergeTarget: String?
    @State private var initialized = false
    @State private var pendingSwitch: ProjectSwitch?
    @State private var deferredOpenURL: URL?
    @State private var windowControlsInsets = EdgeInsets()
    @State private var windowContentHeight: CGFloat?

    private var pageContent: some View {
        Group {
            if showingWelcome {
                ProjectWelcomeView(history: session.recentProjects, hasRecovery: session.hasPendingRecovery,
                                   create: { switchProject(.fresh) }, browse: { showImport(.project) },
                                   open: { switchProject(.recent($0)) }, recover: { switchProject(.recover) },
                                   settings: { sheet = .settings },
                                   library: { openResourceLibrary() })
            } else {
                workspace
            }
        }
        .overlay { if switchingProject { ProgressView().controlSize(.large) } }
        .onChange(of: session.snapshot?.id) { phoneTimeline = TimelineTabState() }
    }

    private var workspace: some View {
        GeometryReader { geometry in
            let compact = UIDevice.current.userInterfaceIdiom == .phone || horizontalSizeClass == .compact
                || geometry.size.width < design.metric("compactWidth")
                || (windowContentHeight ?? geometry.size.height) < design.metric("compactHeight")
            VStack(spacing: 0) {
                header(compact: compact)
                Divider().overlay(WorkbenchTheme.separator)
                if compact {
                    phoneLayout(size: geometry.size)
                } else {
                    DockSurface(node: layout, root: $layout) { panel($0) }
                        .padding(design.metric("dockOuterInset"))
                }
            }
            .onChange(of: session.media.koumori.speech.presentationRequest) {
                if compact { phoneTab = .speechAnalysis } else { layout = layout.revealingSpeechAnalysis() }
            }
        }
        .ignoresSafeArea(keyboardPresentation.isConnected ? .keyboard : [], edges: .bottom)
        .background(WorkbenchTheme.canvas)
        .modifier(ToolbarToolTipOverlay())
    }

    var body: some View {
        pageContent
        .parityBounds("parity.screen", windowSafeArea: true)
        .background {
            WorkbenchKeyboardShortcuts(keyboard: keyboard, presentation: keyboardPresentation,
                                       enabled: shortcutsEnabled, bindings: shortcutBindings, perform: runShortcut)
                .frame(width: 0, height: 0)
                .accessibilityHidden(true)
        }
        .disabled(session.isSavingProject || switchingProject)
        .onChange(of: layout) { _, next in
            if initialized { storedLayout = try? JSONEncoder().encode(next) }
        }
        .onChange(of: namedLayouts) { _, next in
            if initialized { storedPresets = try? JSONEncoder().encode(next) }
        }
        .onChange(of: phoneTab) { _, next in storedTab = next.rawValue }
        .onChange(of: settings.volume) { _, _ in session.media.configurePreview() }
        .onChange(of: settings.previewQuality) { _, _ in session.media.configurePreview() }
        .onChange(of: settings.audioAnalysisRecipe) { _, _ in session.media.analyzeAudio() }
        .onChange(of: session.media.isPlaying) { wasPlaying, isPlaying in
            if wasPlaying, !isPlaying, !session.media.isTransportContinuing {
                session.persistWorkspacePosition()
            }
        }
        .onChange(of: session.media.lastError) { _, message in
            if let message { session.errorMessage = message }
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active { MobileTaskCenter.shared.resumeQueued() }
            else if !showingWelcome { session.flushRecovery() }
            if phase == .background { session.media.pause() }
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
            session.prepareWelcome(windowID: windowID)
        }
        .onOpenURL(perform: handleExternalOpen)
        .onChange(of: session.isSavingProject || switchingProject) { _, busy in
            if !busy, let url = deferredOpenURL {
                deferredOpenURL = nil
                handleExternalOpen(url)
            }
        }
        .fileImporter(
            isPresented: $showingImporter,
            allowedContentTypes: importer.types, allowsMultipleSelection: importer == .mergeProjects
        ) { result in
            let action = importer
            Task {
                switch result {
                case .success(let urls):
                    guard let url = urls.first else { return }
                    switch action {
                    case .mergeProjects:
                        guard mergeTarget == session.snapshot?.id else { return }
                        projectMerge = ProjectMergeSelection(urls: urls, target: mergeTarget)
                    case .project: switchProject(.open(url))
                    case .projectAuthorization: await session.reauthorizeProject(url)
                    case .media: mediaRelink = await session.prepareMediaRelink(url)
                    case .subtitles: subtitleImportReview = await session.prepareSubtitleImport(at: url)
                    case .saveDirectory: saveDestination = ProjectSaveDestination(directory: url)
                    case .projectDirectory: await session.authorizeProjectDirectory(url)
                    }
                case .failure(let error):
                    session.show(error)
                }
            }
        }
        .fileDialogDefaultDirectory(importer == .projectDirectory ? session.projectDirectoryURL : nil)
        .sheet(item: $saveDestination) { destination in
            ProjectSavePanel(session: session, directory: destination.directory)
        }
        .sheet(item: $projectMerge) { selection in
            ProjectMergePanel(session: session, selection: selection)
        }
        .sheet(item: $mediaRelink) { request in
            MediaRelinkPanel(session: session, request: request)
        }
        .sheet(item: $subtitleImportReview) { review in
            SubtitleImportReviewPanel(session: session, review: review)
        }
        .sheet(item: $sheet) { sheet in
            switch sheet {
            case .layouts: LayoutPresetsView(root: $layout, presets: $namedLayouts)
            case .export: ExportPanel(session: session)
            case .videoExport: ExportPanel(session: session, initialMode: .video)
            case .settings: SettingsPanel()
            case .tasks: TaskCenterView()
            case .assets:
                NavigationStack {
                    ProjectAssetsPanel(session: session)
                        .toolbar { ToolbarItem(placement: .cancellationAction) { Button("关闭") { self.sheet = nil } } }
                }
            }
        }
        .fullScreenCover(item: $resourceLibrary) { route in
            ResourceLibraryView(session: session, route: route)
        }
        .confirmationDialog("放弃当前工程的未保存修改？", isPresented: Binding(
            get: { pendingSwitch != nil }, set: { if !$0 { pendingSwitch = nil } }
        ), titleVisibility: .visible, presenting: pendingSwitch) { request in
            Button("放弃修改", role: .destructive) { performSwitch(request) }
            Button("取消", role: .cancel) {}
        }
        .alert("授权工程文件夹？", isPresented: Binding(
            get: { session.projectDirectoryToAuthorize != nil },
            set: { if !$0 { session.projectDirectoryToAuthorize = nil } }
        ), presenting: session.projectDirectoryToAuthorize) { _ in
            Button("选择文件夹") { showImport(.projectDirectory) }
            Button("稍后", role: .cancel) {}
        } message: { directory in
            Text("选择「\(directory.lastPathComponent)」，以便读取工程引用的视频、图片和字体。")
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
                Button("返回欢迎页", systemImage: "house") { returnToWelcome() }
                    .accessibilityIdentifier("workbench.welcome")
                Button("新建工程", systemImage: "doc.badge.plus") {
                    switchProject(.fresh)
                }
                Button("打开工程", systemImage: "folder") { showImport(.project) }
                Button("合并工程", systemImage: "square.stack.3d.up") { showImport(.mergeProjects) }
                    .accessibilityIdentifier("workbench.merge")
                Button("导入字幕", systemImage: "captions.bubble") { showImport(.subtitles) }
                    .accessibilityIdentifier("workbench.import.subtitles")
                if session.media.sourceURL != nil || session.snapshot?.media != nil {
                    Button("重新连接媒体", systemImage: "link") { showImport(.media) }
                } else {
                    Button("打开媒体", systemImage: "video") { showImport(.media) }
                }
                if let source = session.media.sourceURL, session.media.streamOptions.count > 1 {
                    Button("选择媒体流", systemImage: "list.bullet.rectangle") {
                        Task { mediaRelink = await session.prepareMediaRelink(source) }
                    }
                }
                if session.projectAccessNeedsRenewal {
                    Button("重新授权工程", systemImage: "doc.badge.ellipsis") { showImport(.projectAuthorization) }
                }
                if session.projectURL != nil {
                    Button("授权工程文件夹", systemImage: "folder.badge.person.crop") { showImport(.projectDirectory) }
                }
                Divider()
                Button("保存", systemImage: "square.and.arrow.down") { save() }
                Button("另存为", systemImage: "doc.on.doc") { save(asNew: true) }
                Divider()
                Button("资源库", systemImage: "books.vertical") { openResourceLibrary() }
                    .accessibilityIdentifier("workbench.library")
                Button("设置", systemImage: "gearshape") { sheet = .settings }
                    .accessibilityIdentifier("workbench.settings")
                Button("任务中心", systemImage: "tray") { sheet = .tasks }
                    .accessibilityIdentifier("workbench.tasks")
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

            Button { sheet = .tasks } label: {
                Label("\(tasks.activeCount)", systemImage: "tray")
                    .monospacedDigit()
            }
            .accessibilityLabel("任务中心")
            .accessibilityValue(Text(verbatim: String(tasks.activeCount)))
            .accessibilityIdentifier("workbench.tasks.active")
            Button("撤销", systemImage: "arrow.uturn.backward", action: session.undo)
                .labelStyle(.iconOnly)
                .disabled(session.snapshot?.canUndo != true && !session.hasSubtitleDrafts)
            if !compact {
                Button("重做", systemImage: "arrow.uturn.forward", action: session.redo)
                    .labelStyle(.iconOnly)
                    .disabled(session.snapshot?.canRedo != true || session.hasSubtitleDrafts)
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
            .contextMenu {
                Button("视频压制", systemImage: "film.stack") { sheet = .videoExport }
            }
        }
        .buttonStyle(.borderless)
        .padding(.horizontal, design.metric(compact ? "compactHorizontalInset" : "regularHorizontalInset"))
        .padding(windowControlsInsets)
        .frame(minHeight: design.metric("headerMinimumHeight"))
        .background {
            if UIDevice.current.userInterfaceIdiom == .pad {
                WindowControlsInsetsReader(insets: $windowControlsInsets, windowContentHeight: $windowContentHeight)
                    .accessibilityHidden(true)
            }
        }
        .background(WorkbenchTheme.panel)
    }

    private var shortcutsEnabled: Bool {
        !session.isSavingProject && !switchingProject && sheet == nil && !showingImporter && pendingSwitch == nil
            && saveDestination == nil && projectMerge == nil && mediaRelink == nil && subtitleImportReview == nil
            && resourceLibrary == nil && session.errorMessage == nil && session.projectDirectoryToAuthorize == nil
    }

    private var shortcutBindings: [MobileShortcut: [MobileShortcutKey]] {
        var commands: [MobileShortcut] = [.newProject, .openProject, .settings]
        if !showingWelcome {
            commands += [.mergeProject, .importSubtitles, .openMedia, .saveProject, .saveProjectAs, .exportSubtitles, .exportVideo]
            commands += MobileShortcut.allCases.filter(\.isSubtitlePanelAction)
        }
        if session.snapshot?.canUndo == true || session.hasSubtitleDrafts { commands.append(.undo) }
        if session.snapshot?.canRedo == true && !session.hasSubtitleDrafts { commands.append(.redo) }
        if session.media.sourceURL != nil {
            commands += [.play, .previousFrame, .nextFrame, .seekBackward, .seekForward]
        }
        if session.canAuditionSubtitle {
            commands += [.auditionBeforeSubtitle, .auditionAfterSubtitle, .auditionSubtitleBegin, .auditionSubtitle,
                         .auditionSubtitleEnd]
        }
        if session.canSeekSelectedClipBoundary { commands += [.seekClipStart, .seekClipEnd] }
        return settings.workbenchShortcutBindings(for: commands)
    }

    private func runShortcut(_ command: MobileShortcut) {
        switch command {
        case .newProject: switchProject(.fresh)
        case .openProject: showImport(.project)
        case .mergeProject: showImport(.mergeProjects)
        case .importSubtitles: showImport(.subtitles)
        case .openMedia: showImport(.media)
        case .saveProject: save()
        case .saveProjectAs: save(asNew: true)
        case .settings: sheet = .settings
        case .exportSubtitles: sheet = .export
        case .exportVideo: sheet = .videoExport
        case .undo: session.undo()
        case .redo: session.redo()
        case .play: session.togglePlayback()
        case .previousFrame: session.stepPlayback(by: -1)
        case .nextFrame: session.stepPlayback(by: 1)
        case .seekBackward: session.seek(session.projectTime - 5)
        case .seekForward: session.seek(session.projectTime + 5)
        case .auditionBeforeSubtitle, .auditionAfterSubtitle, .auditionSubtitleBegin, .auditionSubtitle, .auditionSubtitleEnd:
            session.auditionSubtitle(command)
        case .seekClipStart, .seekClipEnd: session.seekSelectedClipBoundary(command)
        case .addSubtitle, .deleteSubtitle, .splitSubtitle, .mergeSubtitle, .subtitleDetails, .copyClips, .pasteClips: break
        }
    }

    private var projectStatus: String {
        if session.recoveryDate != nil { return String(localized: "已恢复未保存的修改", locale: settings.locale) }
        let title = String(localized: "AegiNext 工程", locale: settings.locale)
        if session.media.sourceURL != nil { return "\(title) · \(SessionDuration.format(session.media.duration))" }
        return title
    }

    private func phoneLayout(size: CGSize) -> some View {
        let previewHeight = max(design.metric("previewMinimumHeight"), min(
            size.width * design.metric("previewWidthRatio") + design.metric("previewWidthOffset"),
            size.height * design.metric("previewHeightRatio")
        ))
        let sideBySide = verticalSizeClass == .compact && (phoneTab == .more || phoneTab == .speechAnalysis)
        let contentLayout = sideBySide ? AnyLayout(HStackLayout(spacing: 0)) : AnyLayout(VStackLayout(spacing: 0))
        return VStack(spacing: 0) {
            contentLayout {
                PreviewPanel(session: session, compact: true, showImport: showImport)
                    .frame(width: sideBySide ? size.width * design.metric("phoneLandscapePreviewWidthRatio") : nil,
                           height: sideBySide ? nil : previewHeight)
                Divider().overlay(WorkbenchTheme.separator)
                panel(phoneTab, compact: true)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .padding(design.metric("phonePanelInset"))
                    .background(WorkbenchTheme.panel)
            }
            Divider().overlay(WorkbenchTheme.separator)
            HStack(spacing: design.metric("phoneTabSpacing")) {
                ForEach(WorkbenchPanel.phonePanels) { entry in
                    let selected = phoneTab == entry || (phoneTab == .speechAnalysis && entry == .more)
                    Button {
                        phoneTab = entry
                    } label: {
                        VStack(spacing: 4) {
                            Image(systemName: entry == .more ? "ellipsis.circle" : entry.icon)
                                .font(.system(size: design.metric("phoneTabIconSize"), weight: .medium))
                                .frame(height: design.metric("phoneTabIconHeight"))
                            Text(entry.title).font(.caption2).lineLimit(1)
                        }
                        .foregroundStyle(selected ? WorkbenchTheme.accent : Color.secondary)
                        .frame(maxWidth: .infinity, minHeight: design.metric("phoneTabMinimumHeight"))
                        .background(
                            selected ? WorkbenchTheme.accent.opacity(design.metric("phoneTabSelectedOpacity")) : Color.clear,
                            in: RoundedRectangle(cornerRadius: design.metric("phoneTabRadius"))
                        )
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("phone.\(entry.rawValue)")
                    .accessibilityAddTraits(selected ? .isSelected : [])
                }
            }
            .padding(.horizontal, design.metric("phoneTabInset"))
            .padding(.vertical, design.metric("phoneTabVerticalInset"))
            .fixedSize(horizontal: false, vertical: true)
            .background(WorkbenchTheme.inset)
        }
    }

    private func panel(_ entry: WorkbenchPanel, compact: Bool = false) -> AnyView {
        let tabState = compact ? phoneTimeline : nil
        let onSelectCue: ((SubtitleCue?) -> Void)? = tabState.map { state in
            { cue in state.pendingSubtitleLayerID = cue?.layerId }
        }
        return switch entry {
        case .preview: AnyView(PreviewPanel(session: session, showImport: showImport))
        case .timeline:
            AnyView(TimelinePanel(session: session, tabState: tabState)
                .id(tabState.map { ObjectIdentifier($0) }))
        case .subtitles:
            AnyView(SubtitlesPanel(session: session, keyboard: keyboard, onSelectCue: onSelectCue, openSpeech: {
                if compact { phoneTab = .speechAnalysis } else { layout = layout.revealingSpeechAnalysis() }
            }))
        case .speechAnalysis: AnyView(SpeechAnalysisPanel(session: session))
        case .styles: AnyView(StylesPanel(session: session) { openResourceLibrary(.transfer) })
        case .effects:
            AnyView(EffectsPanel(session: session, importEffects: {
                openResourceLibrary(.transfer)
            }, editScript: {
                resourceLibrary = ResourceLibraryRoute(page: .effects, script: $0)
            }))
        case .assets: AnyView(ProjectAssetsPanel(session: session))
        case .more:
            AnyView(
                List {
                    Button("打开工程", systemImage: "folder") { showImport(.project) }
                    Button("工程素材", systemImage: "photo.stack") { sheet = .assets }
                        .accessibilityIdentifier("workbench.assets")
                    Button("资源库", systemImage: "books.vertical") { openResourceLibrary() }
                        .accessibilityIdentifier("workbench.more.library")
                    Button("语音分析", systemImage: WorkbenchPanel.speechAnalysis.icon) {
                        if compact { phoneTab = .speechAnalysis } else { layout = layout.revealingSpeechAnalysis() }
                    }
                    .accessibilityIdentifier("workbench.more.speechAnalysis")
                    Button("导入字幕", systemImage: "captions.bubble") { showImport(.subtitles) }
                        .accessibilityIdentifier("workbench.import.subtitles")
                    Button("打开或重新连接媒体", systemImage: "link") { showImport(.media) }
                    Button("保存工程", systemImage: "square.and.arrow.down") { save() }
                    Button("字幕和视频压制", systemImage: "square.and.arrow.up") { sheet = .export }
                    Button("任务中心", systemImage: "tray") { sheet = .tasks }
                    Button("设置", systemImage: "gearshape") { sheet = .settings }
                    if let issue = session.mediaIssue {
                        Text(issue.message).foregroundStyle(.secondary)
                    } else if let source = session.media.sourceURL {
                        LabeledContent("媒体", value: source.lastPathComponent)
                    }
                }
                .scrollContentBackground(.hidden)
            )
        }
    }

    private func openResourceLibrary(_ page: ResourceLibraryPage = .styles) {
        resourceLibrary = ResourceLibraryRoute(page: page)
    }

    private func showImport(_ action: ImportAction) {
        if action == .mergeProjects { mergeTarget = session.snapshot?.id }
        importer = action
        showingImporter = true
    }

    private func ensureWindowID() {
        if windowID.isEmpty { windowID = UUID().uuidString }
    }

    private func handleExternalOpen(_ url: URL) {
        if session.isSavingProject || switchingProject {
            deferredOpenURL = url
            return
        }
        ensureWindowID()
        session.prepareWelcome(windowID: windowID)
        if session.projectAccessNeedsRenewal, let project = session.projectURL,
           WorkbenchProjectStorage.sameLocation(project, url) {
            Task { await session.reauthorizeProject(url) }
            return
        }
        switchProject(.open(url))
    }

    private func returnToWelcome() {
        session.flushRecovery()
        guard session.errorMessage == nil else { return }
        session.prioritizeExplicitOpen()
        session.media.close()
        session = WorkbenchSession(recentProjects: .shared)
        session.prepareWelcome(windowID: windowID)
        showingWelcome = true
    }

    private func switchProject(_ request: ProjectSwitch) {
        guard !session.isSavingProject, !switchingProject else { return }
        ensureWindowID()
        session.prepareWelcome(windowID: windowID)
        if case .recover = request {
            performSwitch(request)
            return
        }
        if case .recent(let entry) = request, session.isPreviousProject(entry) {
            performSwitch(request)
            return
        }
        if case .open(let url) = request, session.matchesOpenProject(url) {
            session.offerProjectDirectoryAuthorization(for: url)
            return
        }
        if session.containsUnsavedWork || (session.projectURL == nil && session.hasPendingRecovery) {
            pendingSwitch = request
        } else {
            performSwitch(request)
        }
    }

    private func performSwitch(_ request: ProjectSwitch) {
        pendingSwitch = nil
        switchingProject = true
        Task {
            defer { switchingProject = false }
            switch request {
            case .fresh:
                await session.resetProject()
                if session.snapshot != nil, session.errorMessage == nil { showingWelcome = false }
            case .open(let url):
                await session.openProject(url)
                if session.matchesOpenProject(url) { showingWelcome = false }
            case .recent(let entry):
                if session.isPreviousProject(entry) {
                    await session.restorePreviousProject(windowID: windowID, recent: entry)
                    if session.projectURL != nil || session.containsUnsavedWork { showingWelcome = false }
                } else {
                    let url = entry.accessURL
                    await session.openProject(url, replacing: entry.path)
                    if session.matchesOpenProject(url) { showingWelcome = false }
                }
            case .recover:
                await session.restorePreviousProject(windowID: windowID)
                if session.projectURL != nil || session.containsUnsavedWork { showingWelcome = false }
            }
        }
    }

    private func save(asNew: Bool = false) {
        guard !session.isSavingProject else { return }
        if !asNew && session.projectAccessNeedsRenewal {
            showImport(.projectAuthorization)
        } else if asNew || session.projectURL == nil {
            showImport(.saveDirectory)
        } else {
            Task {
                do { try await session.saveToOriginal() }
                catch { session.show(error) }
            }
        }
    }
}
