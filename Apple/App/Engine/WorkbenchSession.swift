import CryptoKit
import Foundation
import Observation

@MainActor
@Observable
final class WorkbenchSession {
    private(set) var snapshot: ProjectSnapshot?
    private(set) var projectURL: URL?
    private(set) var recoveryDate: Date?
    private(set) var previewRevision: UInt64 = 0
    var trackID: String? { didSet { scheduleWorkspaceSelection() } }
    var cueID: String? { didSet { scheduleWorkspaceSelection() } }
    var sceneLayerID: String? { didSet { scheduleWorkspaceSelection() } }
    var sceneTool: SceneCanvasTool = .inactive
    var maskContourID: String?
    var maskNodeID: String?
    var sceneRangeID: String?
    var errorMessage: String?
    var projectDirectoryToAuthorize: URL?
    private(set) var playbackRange: TimelineRange?
    var loopPlayback: Bool { workspaceState.loopPlayback }
    private(set) var workspaceState = ProjectWorkspaceState()
    private(set) var workspacePresentation = UUID()
    @ObservationIgnored private var workspaceWrite: Task<Void, Never>?
    @ObservationIgnored private var workspaceSelectionWrite: Task<Void, Never>?
    @ObservationIgnored private var workspaceRestoring = false
    @ObservationIgnored private var canMigrateLegacyFollow = false
    let media: MediaSession
    let recentProjects: RecentProjectHistory
    var clipTrackState = ClipTrackWorkspace()
    private(set) var isSavingProject = false
    private(set) var mediaIssue: ProjectMediaIssue?
    private(set) var projectAccessNeedsRenewal = false

    @ObservationIgnored let defaults: UserDefaults
    @ObservationIgnored let imageGrants = ImageFileGrants()
    private let storageRoot: URL
    @ObservationIgnored private var projectDirectoryGrant: URL?
    @ObservationIgnored private var projectFolderScope: ScopedFileAccess?
    @ObservationIgnored private var projectGeneration = UUID()
    var resourceEditGeneration: UUID { projectGeneration }
    @ObservationIgnored private var mediaGeneration = UUID()
    @ObservationIgnored private var openingProjectURL: URL?

    private var core: EngineSession?
    private(set) var windowID = ""
    private var autosave: Task<Void, Never>?
    private var hasRecovery = false
    private var subtitleDrafts: [String: String] = [:]
    private var projectStyles: [SubtitleStylePreset] = []
    private var timingDrafts: [String: CueTimingDraft] = [:]
    private var styleDrafts: [String: SubtitleAppearance] = [:]
    private(set) var richDrafts: [String: RichSubtitleDraft] = [:]
    private var projectedCues: [String: SubtitleCue] = [:]
    private var insertionStyles: [String: SubtitleInsertionStyle] = [:]
    private var richSelections: [String: NSRange] = [:]

    init(directory: URL = URL.applicationSupportDirectory.appending(path: "AegiNext"),
         defaults: UserDefaults = .standard, settings: MobileSettings = .shared,
         recentProjects: RecentProjectHistory? = nil) {
        storageRoot = directory
        self.defaults = defaults
        self.recentProjects = recentProjects ?? RecentProjectHistory(defaults: defaults)
        media = MediaSession(settings: settings)
    }

    var track: SubtitleTrack? {
        snapshot?.tracks.first { $0.id == trackID } ?? snapshot?.tracks.first
    }

    var cue: SubtitleCue? {
        track?.cues.first { $0.id == cueID }
    }

    var hasSubtitleDrafts: Bool { !subtitleDrafts.isEmpty }

    var containsUnsavedWork: Bool {
        hasRecovery || !subtitleDrafts.isEmpty
    }

    var availableStyles: [SubtitleStylePreset] {
        projectStyles + (snapshot?.stylePresets ?? [])
    }

    var availableKaraokeStyles: [SubtitleStylePreset] {
        guard let snapshot else { return [] }
        return Self.namedStyles(in: snapshot) + (snapshot.stylePresets ?? [])
    }

    var availableEffects: [SubtitleEffectPreset] {
        guard let snapshot else { return [] }
        let library = snapshot.effectPresets ?? []
        var names = Set(library.map(\.name))
        let subtitleEffects = snapshot.tracks.flatMap(\.cues).flatMap { $0.effects ?? [] }
        let sceneEffects = snapshot.sceneTracks?.flatMap(\.clips).flatMap { $0.effects ?? [] } ?? []
        let project = (subtitleEffects + sceneEffects).compactMap { item -> SubtitleEffectPreset? in
            guard names.insert(item.name).inserted else { return nil }
            return SubtitleEffectPreset(id: "project:" + item.id, name: item.name, source: item.source)
        }
        return project + library
    }

    var title: String {
        if let projectURL {
            return projectURL.deletingPathExtension().lastPathComponent
        }
        let name = snapshot?.name ?? ""
        return name.isEmpty || name == "Untitled" ? String(localized: "无标题工程", locale: MobileSettings.shared.locale) : name
    }

    private var unboundProjectTime = 0.0

    var projectTime: Double {
        media.sourceURL == nil ? unboundProjectTime : media.timeSeconds - playbackOffset
    }

    var playbackOffset: Double {
        snapshot?.media?.playbackOrigin?.seconds ?? 0
    }

    var timelineDuration: Double {
        let cueEnd = snapshot?.tracks.flatMap(\.cues).map(\.end.seconds).max() ?? 0
        let sceneEnd = snapshot?.sceneTracks?.flatMap(\.clips).map(\.end.seconds).max() ?? 0
        return max(10, media.duration - playbackOffset, cueEnd, sceneEnd)
    }

    var directory: URL { storageRoot }

    var projectDirectoryURL: URL? {
        if let projectURL { return projectURL.deletingLastPathComponent() }
        guard let draftResourceDirectory, FileManager.default.fileExists(atPath: draftResourceDirectory.path) else { return nil }
        return draftResourceDirectory
    }

    var draftResourceDirectory: URL? {
        guard let id = snapshot?.id, projectURL == nil else { return nil }
        return directory.appending(path: "DraftResources/\(windowID)/\(id)", directoryHint: .isDirectory)
    }

    var projectDirectoryAccessURL: URL? { projectDirectoryGrant ?? projectURL }

    var libraryDirectory: URL {
        directory.appending(path: "EffectLibrary", directoryHint: .isDirectory)
    }

    var recoveryURL: URL {
        directory.appending(path: "Recovery/\(windowID).aeginext")
    }

    var overlayCues: [SubtitleOverlayCue] {
        overlayCues(trackIDs: nil)
    }

    func overlayCues(trackIDs: Set<String>?) -> [SubtitleOverlayCue] {
        guard let snapshot else { return [] }
        let tracks = snapshot.tracks.filter { trackIDs?.contains($0.id) ?? true }
        return tracks.enumerated().flatMap { index, track in
            track.cues.map { cue in
                SubtitleOverlayFactory.make(cue: cue, stackIndex: index, playbackOffset: playbackOffset,
                                            width: snapshot.width, height: snapshot.height)
            }
        }
    }

    func frameProvider(trackIDs: Set<String>? = nil, frozen: Bool = false) throws -> SubtitleFrameProvider? {
        guard let snapshot, let core else { return nil }
        let renderingCore: EngineSession
        if frozen {
            renderingCore = try EngineSession()
            _ = try renderingCore.open(core.save())
        } else {
            renderingCore = core
        }

        let offset = playbackOffset
        let fallback = overlayCues(trackIDs: trackIDs)
        let tracks = snapshot.tracks.filter { trackIDs?.contains($0.id) ?? true }
        let layerRows = Dictionary(tracks.enumerated().flatMap { index, track in
            track.cues.map { ($0.layerId, index) }
        }, uniquingKeysWith: { a, _ in a })
        return { at in
            guard let frame = try? renderingCore.frame(seconds: at - offset) else {
                return fallback.filter { at >= $0.start && at < $0.end }
            }
            return frame.cues.compactMap { cue in
                guard let index = layerRows[cue.layerId] else { return nil }
                return SubtitleOverlayFactory.make(cue: cue, stackIndex: index, playbackOffset: offset,
                                                   width: frame.width, height: frame.height, applyTransform: true)
            }
        }
    }

    func imageProvider(trackIDs: Set<String>? = nil, frozen: Bool = false, previewSize: CGSize? = nil) throws -> SubtitleImageProvider? {
        guard let snapshot, let core, core.hasSharedRenderer else { return nil }
        let allTracks = Set(snapshot.tracks.map(\.id) + (snapshot.sceneTracks?.map(\.id) ?? []))
        let subset = trackIDs.map { $0.intersection(allTracks) }
        let selectedTracks = subset == allTracks ? nil : subset
        let renderingCore: EngineSession
        if frozen {
            renderingCore = try EngineSession()
            _ = try renderingCore.open(core.save())
            _ = try renderingCore.state(library: libraryDirectory)
        } else {
            renderingCore = core
        }
        let width = previewSize.map { Int($0.width) } ?? snapshot.width
        let height = previewSize.map { Int($0.height) } ?? snapshot.height
        let offset = playbackOffset
        let directory = projectDirectoryURL
        let scope = projectDirectoryAccessURL.map(ScopedFileAccess.init)
        return { time, _ in
            defer { withExtendedLifetime(scope) {} }
            return try renderingCore.render(seconds: time - offset, width: width, height: height,
                                            projectDirectory: directory?.path,
                                            trackIDs: selectedTracks, preview: previewSize != nil)
        }
    }

    private var projectPathKey: String { "projectPath.\(windowID)" }
    private var projectBookmarkKey: String { "projectBookmark.\(windowID)" }
    private var projectDirectoryBookmarkKey: String { "projectDirectoryBookmark.\(windowID)" }
    private var positionKey: String { "projectPosition.\(windowID)" }
    private var savedMirrorURL: URL { directory.appending(path: "Recovery/\(windowID).saved.aeginext") }
    private var rememberedProjectURL: URL? { defaults.string(forKey: projectPathKey).map { URL(fileURLWithPath: $0) } }
    private var recoveryEnvelopeURL: URL { recoveryURL.deletingPathExtension().appendingPathExtension("recovery.json") }

    var hasPendingRecovery: Bool {
        guard !windowID.isEmpty else { return false }
        return FileManager.default.fileExists(atPath: recoveryEnvelopeURL.path) ||
            FileManager.default.fileExists(atPath: recoveryURL.path)
    }

    func prepareWelcome(windowID: String) {
        self.windowID = windowID
    }

    func isPreviousProject(_ entry: RecentProject) -> Bool {
        rememberedProjectURL.map { WorkbenchProjectStorage.sameLocation($0, entry.file) } ?? false
    }

    func initialize(windowID: String) {
        guard core == nil else { return }
        self.windowID = windowID
        do {
            try FileManager.default.createDirectory(at: libraryDirectory, withIntermediateDirectories: true)
            let initial = try EngineSession()
            let snapshot = try initial.state(library: libraryDirectory)
            core = initial
            refresh(snapshot)
        } catch {
            show(error)
        }
    }

    func prioritizeExplicitOpen() {
        projectDirectoryToAuthorize = nil
        openingProjectURL = nil
        projectGeneration = UUID()
        mediaGeneration = UUID()
    }

    func matchesOpenProject(_ url: URL) -> Bool {
        [projectAccessNeedsRenewal ? nil : projectURL, openingProjectURL].compactMap { $0 }.contains {
            WorkbenchProjectStorage.sameLocation($0, url)
        }
    }

    func offerProjectDirectoryAuthorization(for url: URL) {
        guard projectDirectoryGrant == nil, !projectAccessNeedsRenewal, let projectURL,
              WorkbenchProjectStorage.sameLocation(projectURL, url) else { return }
        projectDirectoryToAuthorize = projectURL.deletingLastPathComponent()
    }

    func restorePreviousProject(windowID: String, recent: RecentProject? = nil) async {
        initialize(windowID: windowID)
        guard core != nil, projectURL == nil, !containsUnsavedWork else { return }
        prioritizeExplicitOpen()
        let generation = projectGeneration
        let location = WorkbenchProjectStorage.resolve(recent?.bookmark) ??
            WorkbenchProjectStorage.resolve(defaults.data(forKey: projectBookmarkKey))
        let previousURL = location?.url ?? recent?.file ?? rememberedProjectURL
        let directory = matchingProjectDirectoryGrant(for: previousURL)
        let position = defaults.data(forKey: positionKey).flatMap { try? JSONDecoder().decode(WorkbenchPosition.self, from: $0) }

        var recoveryError: Error?
        if hasPendingRecovery {
            do {
                let envelope = try readRecovery()
                let recovered = try EngineSession()
                _ = try recovered.open(envelope.bytes)
                let state = try recovered.state(library: libraryDirectory)
                guard generation == projectGeneration else { return }
                activate(recovered, state: state, url: previousURL, directory: directory)
                projectAccessNeedsRenewal = previousURL != nil && (location == nil ||
                    !(previousURL.map { file in
                        let access = ScopedFileAccess(file)
                        return withExtendedLifetime(access) { FileManager.default.isReadableFile(atPath: file.path) }
                    } ?? false))
                subtitleDrafts = envelope.drafts
                richDrafts = envelope.richDrafts ?? [:]
                for (id, draft) in richDrafts {
                    if let text = subtitleDrafts[id] {
                        projectedCues[id] = try draft.preview(id: id, text: text, engine: recovered)
                    }
                }
                hasRecovery = true
                if let previousURL, !projectAccessNeedsRenewal {
                    storeProjectBookmark(previousURL, replacing: rememberedProjectURL?.path)
                }
                let source = FileManager.default.fileExists(atPath: recoveryEnvelopeURL.path) ? recoveryEnvelopeURL : recoveryURL
                recoveryDate = try? source.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate
                let time = await restoreWorkspace(legacy: envelope.position ?? position, generation: generation)
                guard generation == projectGeneration else { return }
                await openReferencedMedia(generation: generation, restoreTime: time)
                return
            } catch {
                recoveryError = error
            }
        }

        if let file = location?.url ?? recent?.file {
            await loadProject(file, directoryAccess: directory, restore: position, generation: generation,
                              isRestoring: true, replacing: rememberedProjectURL?.path)
        } else if previousURL != nil || defaults.data(forKey: projectBookmarkKey) != nil {
            await restoreSavedMirror(at: previousURL, directory: directory, position: position, generation: generation)
            if generation == projectGeneration {
                errorMessage = String(localized: "工程授权已失效，请通过「工程 → 重新授权工程」选择原文件。")
            }
        }
        if generation == projectGeneration, let recoveryError {
            show(recoveryError)
        }
    }

    func openProject(_ url: URL, replacing previousPath: String? = nil) async {
        guard !isSavingProject, !matchesOpenProject(url) else { return }
        prioritizeExplicitOpen()
        let generation = projectGeneration
        await loadProject(url, directoryAccess: matchingProjectDirectoryGrant(for: url), restore: nil,
                          generation: generation, isRestoring: false, replacing: previousPath)
    }

    func resetProject() async {
        guard !isSavingProject else { return }
        prioritizeExplicitOpen()
        do {
            try FileManager.default.createDirectory(at: libraryDirectory, withIntermediateDirectories: true)
            let replacement = try EngineSession()
            let snapshot = try replacement.state(library: libraryDirectory)
            activate(replacement, state: snapshot, url: nil, directory: nil)
            workspaceRestoring = false
            clearRecovery()
            defaults.removeObject(forKey: projectPathKey)
            defaults.removeObject(forKey: projectBookmarkKey)
            defaults.removeObject(forKey: projectDirectoryBookmarkKey)
            try? FileManager.default.removeItem(at: savedMirrorURL)
            defaults.removeObject(forKey: positionKey)
        } catch {
            show(error)
        }
    }

    private func loadProject(_ url: URL, directoryAccess: URL?, restore: WorkbenchPosition?,
                             generation: UUID, isRestoring: Bool, replacing previousPath: String?) async {
        openingProjectURL = url
        defer { if generation == projectGeneration { openingProjectURL = nil } }
        do {
            try FileManager.default.createDirectory(at: libraryDirectory, withIntermediateDirectories: true)
            let bytes = try await Task.detached(priority: .userInitiated) {
                try WorkbenchProjectStorage.read(url, directoryAccess: directoryAccess)
            }.value
            guard generation == projectGeneration, !Task.isCancelled else { return }
            let replacement = try EngineSession()
            _ = try replacement.open(bytes)
            let state = try replacement.state(library: libraryDirectory)
            activate(replacement, state: state, url: url, directory: directoryAccess)
            if !isRestoring {
                clearRecovery()
                offerProjectDirectoryAuthorization(for: url)
            }
            storeProjectBookmark(url, replacing: previousPath)
            cacheSavedProject(bytes)
            let time = await restoreWorkspace(legacy: restore, generation: generation)
            guard generation == projectGeneration else { return }
            await openReferencedMedia(generation: generation, restoreTime: time)
            if generation == projectGeneration { persistWorkspacePosition() }
        } catch {
            if generation == projectGeneration, !Task.isCancelled {
                if isRestoring {
                    await restoreSavedMirror(at: url, directory: directoryAccess, position: restore, generation: generation)
                    if generation == projectGeneration {
                        errorMessage = String(localized: "无法重新打开上次的工程，请重新选择文件。") + "\n" + error.localizedDescription
                    }
                } else {
                    show(error)
                }
            }
        }
    }

    private func restoreSavedMirror(at url: URL?, directory: URL?, position: WorkbenchPosition?,
                                    generation: UUID) async {
        guard generation == projectGeneration else { return }
        if let bytes = try? Data(contentsOf: savedMirrorURL), let core = try? EngineSession(),
           (try? core.open(bytes)) != nil, let state = try? core.state(library: libraryDirectory) {
            activate(core, state: state, url: url, directory: directory)
            let time = await restoreWorkspace(legacy: position, generation: generation)
            guard generation == projectGeneration else { return }
            projectAccessNeedsRenewal = true
            await openReferencedMedia(generation: generation, restoreTime: time)
        } else {
            projectAccessNeedsRenewal = url != nil
        }
    }

    private func cacheSavedProject(_ bytes: Data) {
        do {
            try FileManager.default.createDirectory(at: savedMirrorURL.deletingLastPathComponent(), withIntermediateDirectories: true)
            try bytes.write(to: savedMirrorURL, options: .atomic)
        } catch {
            NSLog("AegiNext saved project recovery: %@", error.localizedDescription)
        }
    }

    func reauthorizeProject(_ url: URL) async {
        guard !isSavingProject else { return }
        if projectURL == nil && !containsUnsavedWork {
            await openProject(url)
            return
        }
        let generation = projectGeneration
        do {
            let bytes = try await Task.detached(priority: .userInitiated) {
                try WorkbenchProjectStorage.read(url)
            }.value
            guard generation == projectGeneration, !Task.isCancelled else { return }
            let verifier = try EngineSession()
            let verified = try verifier.open(bytes)
            guard verified.id == snapshot?.id else {
                throw EngineError(message: String(localized: "请选择原工程文件。"))
            }
            let position = projectTime
            let previousPath = projectURL?.path
            projectURL = url
            setProjectDirectoryGrant(matchingProjectDirectoryGrant(for: url))
            storeProjectBookmark(url, replacing: previousPath)
            cacheSavedProject(bytes)
            projectAccessNeedsRenewal = false
            offerProjectDirectoryAuthorization(for: url)
            previewRevision &+= 1
            await openReferencedMedia(generation: generation, restoreTime: position)
        } catch {
            if generation == projectGeneration, !Task.isCancelled { show(error) }
        }
    }

    private func activate(_ core: EngineSession, state: ProjectSnapshot, url: URL?, directory: URL?) {
        media.close()
        workspaceSelectionWrite?.cancel()
        workspaceRestoring = true
        canMigrateLegacyFollow = false
        playbackRange = nil
        workspaceState = ProjectWorkspaceState()
        workspacePresentation = UUID()
        mediaIssue = nil
        errorMessage = nil
        projectAccessNeedsRenewal = false
        self.core = core
        unboundProjectTime = 0
        projectURL = url
        setProjectDirectoryGrant(directory)
        projectStyles = Self.namedStyles(in: state)
        refresh(state, resetSelection: true)
    }

    func prepareMediaRelink(_ url: URL) async -> MediaRelinkRequest? {
        guard !isSavingProject else { return nil }
        let token = UUID()
        mediaGeneration = token
        do {
            let streams = try await media.inspectStreams(at: url)
            guard token == mediaGeneration, !Task.isCancelled else { return nil }
            let reference = snapshot?.media
            let video = reference?.videoStreamIndex ?? (reference == nil ? streams.first { $0.isVideo }?.id : nil)
            let audio = reference?.audioStreamIndex ?? (reference == nil ? streams.first { !$0.isVideo }?.id : nil)
            return MediaRelinkRequest(id: token, url: url, streams: streams,
                                      initialVideo: streams.contains { $0.isVideo && $0.id == video } ? video : nil,
                                      initialAudio: streams.contains { !$0.isVideo && $0.id == audio } ? audio : nil)
        } catch {
            if token == mediaGeneration, !Task.isCancelled { show(error) }
            return nil
        }
    }

    func openMedia(_ url: URL) async {
        guard let request = await prepareMediaRelink(url) else { return }
        let video = request.initialVideo ?? request.streams.first { $0.isVideo }?.id
        let audio = request.initialAudio ?? request.streams.first { !$0.isVideo }?.id
        _ = await relinkMedia(request, videoIndex: video, audioIndex: audio)
    }

    @discardableResult
    func relinkMedia(_ request: MediaRelinkRequest, videoIndex: Int?, audioIndex: Int?) async -> Bool {
        guard request.id == mediaGeneration, !isSavingProject else { return false }
        let generation = projectGeneration
        let previousTime = projectTime
        do {
            let prepared = try await media.prepareOpen(url: request.url, videoIndex: videoIndex, audioIndex: audioIndex,
                                                       useProjectSelection: true)
            guard request.id == mediaGeneration, generation == projectGeneration, !Task.isCancelled, !isSavingProject else { return false }
            var command = EngineCommand(kind: "bindMedia")
            command.path = request.url.path
            command.projectPath = projectURL?.path
            command.audioOnly = prepared.selection.video == nil
            command.hasAudio = prepared.selection.audio != nil
            command.videoStreamIndex = prepared.selection.videoIndex
            command.audioStreamIndex = prepared.selection.audioIndex
            guard perform(command) else { return false }
            media.adopt(prepared)
            playbackRange = nil
            mediaIssue = nil
            storeMediaBookmark(request.url)
            seek(previousTime)
            persistWorkspacePosition()
            return true
        } catch {
            if request.id == mediaGeneration, generation == projectGeneration, !Task.isCancelled { show(error) }
            return false
        }
    }

    func authorizeProjectDirectory(_ directory: URL) async {
        guard let projectDirectoryURL,
              WorkbenchProjectStorage.sameLocation(projectDirectoryURL, directory) else {
            errorMessage = String(localized: "请选择当前工程文件所在的文件夹。")
            return
        }
        setProjectDirectoryGrant(directory)
        guard let projectURL else { return }
        storeProjectBookmark(projectURL)
        let position = projectTime
        let generation = projectGeneration
        if let location = workspaceLocation(), let core {
            let previous = workspaceWrite
            await previous?.value
            let loaded = await ProjectWorkspaceStore.shared.read(location, engine: core)
            guard generation == projectGeneration, self.core === core else { return }
            if loaded.hasSavedState { applyWorkspaceState(loaded.state) }
            else { persistFullWorkspace() }
        }
        if let snapshot { refresh(snapshot) }
        await openReferencedMedia(generation: generation, restoreTime: position)
    }

    func select(track: SubtitleTrack) {
        sceneLayerID = nil
        sceneRangeID = nil
        trackID = track.id
        if !track.cues.contains(where: { $0.id == cueID }) {
            cueID = track.cues.first?.id
        }
    }

    func select(cue: SubtitleCue, track: SubtitleTrack) {
        sceneLayerID = nil
        sceneRangeID = nil
        trackID = track.id
        cueID = cue.id
        seek(cue.start.seconds)
    }

    func seek(_ time: Double) {
        if media.sourceURL == nil {
            if time.isFinite { unboundProjectTime = min(timelineDuration, max(0, time)) }
        } else {
            media.seekTransport(to: max(0, time + playbackOffset), selection: playbackRange,
                                origin: playbackOffset, loop: loopPlayback)
        }
        persistWorkspacePosition()
    }

    func stepPlayback(by count: Int) {
        if media.sourceURL == nil {
            seek(projectTime + Double(count) / media.frameRate)
        } else {
            media.step(by: count) { [weak self] in self?.persistWorkspacePosition() }
        }
    }

    func togglePlayback() {
        media.toggleTransport(selection: playbackRange, origin: playbackOffset, loop: loopPlayback)
        persistWorkspacePosition()
    }

    func setLoopPlayback(_ loop: Bool) {
        workspaceState.loopPlayback = loop
        media.setTransportLoop(loop)
        writeWorkspace([.loopPlayback])
    }

    func migrateLegacyFollowPlayback(_ follow: Bool) -> Bool {
        guard canMigrateLegacyFollow else { return false }
        canMigrateLegacyFollow = false
        if workspaceState.followPlayback != follow { setFollowPlayback(follow) }
        return true
    }

    func setFollowPlayback(_ follow: Bool) {
        canMigrateLegacyFollow = false
        workspaceState.followPlayback = follow
        writeWorkspace([.followPlayback])
    }

    func setWorkspaceCollapsedTracks(_ ids: Set<String>) {
        let next = ids.sorted()
        guard workspaceState.timeline.collapsedTrackIds != next else { return }
        workspaceState.timeline.collapsedTrackIds = next
        writeWorkspace([.collapsedTrackIds])
    }

    func setWorkspaceViewport(_ viewport: TimelineViewportState) {
        let next = ProjectWorkspaceState.Viewport(viewport)
        guard workspaceState.viewport != next else { return }
        workspaceState.viewport = next
        writeWorkspace([.viewport])
    }

    func setWorkspaceDisabledTracks(_ ids: Set<String>) {
        workspaceState.disabledPreviewTrackIds = ids.sorted()
        writeWorkspace([.disabledPreviewTrackIds])
    }

    func setPlaybackRange(_ range: TimelineRange) {
        playbackRange = range
        media.updateTransport(selection: range, origin: playbackOffset, loop: loopPlayback)
    }

    func clearPlaybackRangeAndSeek(to time: Double) {
        playbackRange = nil
        if media.sourceURL == nil {
            seek(time)
        } else {
            media.updateTransport(selection: nil, origin: playbackOffset, loop: loopPlayback,
                                  seekTo: time + playbackOffset)
            persistWorkspacePosition()
        }
    }

    func addCue(start: Double? = nil, end: Double? = nil, text: String = "") {
        let begin = max(0, start ?? projectTime)
        addCue(start: MediaTimestamp(seconds: begin), end: end.map(MediaTimestamp.init(seconds:)), text: text)
    }

    @discardableResult
    func addCue(start: MediaTimestamp, end: MediaTimestamp? = nil, text: String = "", trackID: String? = nil) -> Bool {
        let target = trackID ?? track?.id ?? snapshot?.tracks.first?.id
        var command = EngineCommand(kind: "appendCue")
        command.trackId = target
        command.text = text
        command.start = start
        command.end = end
        let previous = Set(snapshot?.tracks.first(where: { $0.id == target })?.cues.map(\.id) ?? [])
        guard perform(command), let created = snapshot?.tracks.first(where: { $0.id == target })?.cues
            .first(where: { !previous.contains($0.id) }) else { return false }
        clipTrackState.clearClipSelection()
        sceneLayerID = nil
        sceneRangeID = nil
        self.trackID = target
        cueID = created.id
        return true
    }

    func replaceText(_ text: String, cue: SubtitleCue) -> Bool {
        guard richDrafts[cue.id] != nil || !text.utf16.elementsEqual(cue.text.utf16) else { return true }
        var command = EngineCommand(kind: "replaceText")
        command.id = cue.id
        command.layerId = cue.layerId
        command.text = text
        command.baseText = richDrafts[cue.id]?.baseText
        command.textEdits = richDrafts[cue.id]?.textEdits
        if perform(command) {
            clearSubtitleDraft(cue.id)
            return true
        }
        return false
    }

    func draftText(for cue: SubtitleCue) -> String {
        subtitleDrafts[cue.id] ?? cue.text
    }

    func setDraftText(_ value: String, for cue: SubtitleCue) {
        clearSubtitleDraft(cue.id)
        subtitleDrafts[cue.id] = value.utf16.elementsEqual(cue.text.utf16) ? nil : value
        scheduleRecovery()
    }

    func clearSubtitleDraft(_ id: String) {
        richDrafts[id] = nil
        projectedCues[id] = nil
        subtitleDrafts[id] = nil
    }

    func projectedCue(_ cue: SubtitleCue) -> SubtitleCue {
        projectedCues[cue.id] ?? cue
    }

    func insertionStyle(for cue: SubtitleCue) -> SubtitleInsertionStyle? { insertionStyles[cue.id] }

    func setInsertionStyle(_ change: SubtitleAppearance?, state: KaraokeEditingState, for cue: SubtitleCue) {
        let selection = richSelection(for: cue)
        guard selection.length == 0 else { return }
        let projected = projectedCue(cue)
        let offset = min(selection.location, max(0, projected.text.utf16.count - 1))
        var pending = insertionStyles[cue.id] ?? SubtitleInsertionStyle()
        let inherited = pending[state] ?? projected.rangeStyle(at: offset, state: state) ?? SubtitleAppearance()
        pending[state] = change.map { inherited.overlaying($0) } ?? SubtitleAppearance()
        insertionStyles[cue.id] = pending
    }

    @discardableResult
    func acceptSubtitleEdit(_ value: String, range: NSRange?, selection: NSRange, cue: SubtitleCue, inline: Bool = false) -> Bool {
        let old = draftText(for: cue)
        guard !value.utf16.elementsEqual(old.utf16) else { return true }
        var draft = richDrafts[cue.id] ?? RichSubtitleDraft(baseText: cue.text)
        if draft.textEdits.isEmpty, !old.utf16.elementsEqual(cue.text.utf16) {
            draft.textEdits.append(SubtitleTextEdit(from: cue.text, to: old, range: nil))
        }
        let edit = SubtitleTextEdit(from: old, to: value, range: range, insertionStyle: inline ? nil : insertionStyles[cue.id])
        draft.textEdits.append(edit)
        do {
            let projected = try draft.preview(id: cue.id, text: value, engine: engine())
            if value.utf16.elementsEqual(cue.text.utf16) && projected == cue {
                clearSubtitleDraft(cue.id)
            } else {
                projectedCues[cue.id] = projected
                richDrafts[cue.id] = draft
                subtitleDrafts[cue.id] = value
            }
            if inline || selection.length > 0 { insertionStyles[cue.id] = nil }
            richSelections[cue.id] = selection
            scheduleRecovery()
            return true
        } catch {
            show(error)
            return false
        }
    }

    func addTrack(named name: String) {
        let before = Set(snapshot?.tracks.map(\.id) ?? [])
        var command = EngineCommand(kind: "appendTrack")
        command.name = name
        if perform(command), let added = snapshot?.tracks.first(where: { !before.contains($0.id) }) {
            select(track: added)
        }
    }

    func removeCue(_ cue: SubtitleCue) {
        var command = EngineCommand(kind: "removeCue")
        command.id = cue.id
        if perform(command) { clearSubtitleDraft(cue.id) }
    }

    func updateTiming(cue: SubtitleCue, start: MediaTimestamp, end: MediaTimestamp) {
        guard end.seconds > start.seconds else {
            errorMessage = "字幕终点必须晚于起点。"
            return
        }
        var command = EngineCommand(kind: "updateTiming")
        command.id = cue.id
        command.layerId = cue.layerId
        command.start = start
        command.end = end
        if perform(command) { timingDrafts.removeValue(forKey: cue.id) }
    }

    @discardableResult
    func setStyle(_ style: SubtitleAppearance, cue: SubtitleCue) -> Bool {
        var command = EngineCommand(kind: "applyStyle")
        command.id = cue.id
        command.style = style
        return applyStyle(command, cue: cue)
    }

    func applyStylePreset(_ preset: SubtitleStylePreset, cue: SubtitleCue) -> Bool {
        if preset.id.hasPrefix("project:") { return setStyle(preset.style, cue: cue) }
        var command = EngineCommand(kind: "applyStyle", id: cue.id)
        command.presetId = preset.id
        return applyStyle(command, cue: cue)
    }

    private func applyStyle(_ command: EngineCommand, cue: SubtitleCue) -> Bool {
        guard perform(command) else { return false }
        styleDrafts.removeValue(forKey: cue.id)
        return true
    }

    func timingDraft(for cue: SubtitleCue) -> CueTimingDraft {
        timingDrafts[cue.id] ?? CueTimingDraft(start: cue.start.display, end: cue.end.display)
    }

    func setTimingDraft(_ draft: CueTimingDraft, for cue: SubtitleCue) {
        timingDrafts[cue.id] = draft
    }

    func styleDraft(for cue: SubtitleCue) -> SubtitleAppearance {
        styleDrafts[cue.id] ?? cue.style ?? SubtitleAppearance()
    }

    func setStyleDraft(_ draft: SubtitleAppearance, for cue: SubtitleCue) {
        styleDrafts[cue.id] = draft
    }

    func richSelection(for cue: SubtitleCue) -> NSRange {
        let selected = richSelections[cue.id] ?? NSRange(location: 0, length: 0)
        return Range(selected, in: draftText(for: cue)) == nil ? NSRange(location: 0, length: 0) : selected
    }

    func setRichSelection(_ range: NSRange, for cue: SubtitleCue) {
        if range != richSelection(for: cue) { insertionStyles[cue.id] = nil }
        richSelections[cue.id] = range
    }

    func applyInlineStyle(_ style: SubtitleAppearance?, selection: NSRange, cue: SubtitleCue) {
        guard selection.length > 0, Range(selection, in: cue.text) != nil else {
            errorMessage = "请选择完整的字符范围。"
            return
        }
        var command = EngineCommand(kind: style == nil ? "clearInlineStyle" : "applyInlineStyle")
        command.id = cue.id
        command.startIndex = selection.location
        command.length = selection.length
        command.style = style
        perform(command)
    }

    @discardableResult
    func saveStyle(_ name: String, cue: SubtitleCue) -> Bool {
        var command = EngineCommand(kind: "saveStyle")
        command.name = name
        command.id = cue.id
        return perform(command, persist: false)
    }

    func refreshEffectLibrary() throws {
        if let core, snapshot != nil {
            snapshot = try core.state(library: libraryDirectory)
            previewRevision &+= 1
        }
        ProjectFontRegistry.registerLibrary(libraryDirectory)
    }

    func applyEffect(_ preset: SubtitleEffectPreset, layerID: String) {
        var command = EngineCommand(kind: "applyEffect")
        command.layerId = layerID
        command.presetId = preset.id.hasPrefix("project:") ? nil : preset.id
        command.name = preset.name
        command.source = preset.source
        perform(command)
    }

    func updateEffect(layerID: String, effect: SubtitleEffect, start: MediaTimestamp, end: MediaTimestamp,
                      enabled: Bool, parameters: [String: EngineScalar]) {
        guard start.seconds >= 0, end.seconds > start.seconds else {
            errorMessage = "特效终点必须晚于起点。"
            return
        }
        var command = EngineCommand(kind: "updateEffect")
        command.layerId = layerID
        command.effectId = effect.id
        command.start = start
        command.end = end
        command.isEnabled = enabled
        command.parameters = parameters
        perform(command)
    }

    func removeEffect(_ effect: SubtitleEffect, layerID: String) {
        var command = EngineCommand(kind: "removeEffect")
        command.layerId = layerID
        command.effectId = effect.id
        perform(command)
    }

    func undo() { replayEdit("undo") }

    func redo() { replayEdit("redo") }

    private func replayEdit(_ kind: String) {
        if hasSubtitleDrafts {
            // A timeline selection can change while a different cue still owns the pending edit.
            let active = cue.flatMap { subtitleDrafts[$0.id] == nil ? nil : $0 }
            guard kind == "undo",
                  let pending = active ?? snapshot?.tracks.flatMap(\.cues).first(where: { subtitleDrafts[$0.id] != nil }),
                  commitSubtitleDraft(pending) else { return }
        }
        insertionStyles.removeAll()
        let reference = snapshot?.media
        let time = projectTime
        guard perform(EngineCommand(kind: kind)), snapshot?.media != reference else { return }
        let generation = projectGeneration
        let request = UUID()
        mediaGeneration = request
        Task {
            guard generation == projectGeneration, request == mediaGeneration else { return }
            await openReferencedMedia(generation: generation, restoreTime: time)
        }
    }

    func bytes() throws -> Data {
        if let snapshot {
            for cue in snapshot.tracks.flatMap(\.cues) {
                if let draft = subtitleDrafts[cue.id], !replaceText(draft, cue: cue) {
                    throw EngineError(message: errorMessage ?? "无法保存字幕草稿。")
                }
            }
        }
        return try engine().save()
    }

    func bytesForASS(track: SubtitleTrack? = nil) throws -> Data {
        try exportSubtitles(track: track, isSRT: false)
    }

    func exportSubtitles(track: SubtitleTrack?, isSRT: Bool) throws -> Data {
        _ = try bytes()
        var command = EngineCommand(kind: isSRT ? "exportSrt" : "exportAss")
        command.trackId = track?.id
        return try engine().request(command)
    }

    func saveToOriginal() async throws {
        guard let projectURL else { throw CocoaError(.fileNoSuchFile) }
        guard !projectAccessNeedsRenewal else { throw CocoaError(.fileWriteNoPermission) }
        try await saveProject(to: projectURL, targetAccess: projectURL, overwrite: true)
    }

    func projectSaveURL(in directory: URL, named name: String) throws -> URL {
        let base = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let stem = base.lowercased().hasSuffix(".aeginext") ? String(base.dropLast(9)) : base
        guard !stem.isEmpty, stem != ".", stem != "..", !stem.contains("/"), !stem.contains("\\"),
              !stem.unicodeScalars.contains(where: CharacterSet.controlCharacters.contains) else {
            throw EngineError(message: String(localized: "请输入有效的工程文件名。"))
        }
        return directory.appending(path: stem + ".aeginext", directoryHint: .notDirectory)
    }

    func saveCopy(in directory: URL, named name: String, overwrite: Bool) async throws {
        let destination = try projectSaveURL(in: directory, named: name)
        try await saveProject(to: destination, targetAccess: directory, overwrite: overwrite)
    }

    private func saveProject(to destination: URL, targetAccess: URL, overwrite: Bool) async throws {
        guard !isSavingProject else { return }
        _ = try bytes()
        flushRecovery()
        let current = try engine()
        let previousLocation = projectURL
        let sourceDirectory = projectDirectoryURL
        let sourceAccess = projectDirectoryAccessURL
        let draftResources = draftResourceDirectory
        isSavingProject = true
        defer { isSavingProject = false }
        let saved: ProjectSnapshot
        do {
            let pending = workspaceWrite
            await pending?.value
            saved = try await Task.detached(priority: .userInitiated) {
                try WorkbenchProjectStorage.save(current, to: destination, sourceDirectory: sourceDirectory,
                                                 sourceAccess: sourceAccess, targetAccess: targetAccess, overwrite: overwrite)
            }.value
        } catch {
            isSavingProject = false
            if containsUnsavedWork { scheduleRecovery() }
            throw error
        }
        projectURL = destination
        if let draftResources, FileManager.default.fileExists(atPath: draftResources.path) {
            try? FileManager.default.removeItem(at: draftResources)
        }
        if WorkbenchProjectStorage.sameLocation(targetAccess, destination.deletingLastPathComponent()) {
            setProjectDirectoryGrant(targetAccess)
        }
        projectAccessNeedsRenewal = false
        storeProjectBookmark(destination)
        if let bytes = try? current.save() { cacheSavedProject(bytes) }
        refresh(saved)
        if let source = media.sourceURL { storeMediaBookmark(source) }
        clearRecovery()
        if previousLocation != destination {
            persistFullWorkspace()
            await workspaceWrite?.value
        } else {
            persistWorkspacePosition()
        }
    }

    private func workspaceLocation() -> ProjectWorkspaceStore.Location? {
        guard let projectId = snapshot?.id else { return nil }
        return .init(projectId: projectId, project: projectURL, directoryAccess: projectDirectoryGrant,
                     privateDirectory: storageRoot)
    }

    private func restoreWorkspace(legacy: WorkbenchPosition?, generation: UUID) async -> Double? {
        guard let location = workspaceLocation(), let core else {
            workspaceRestoring = false
            return restorePosition(legacy)
        }
        let pending = workspaceWrite
        await pending?.value
        let loaded = await ProjectWorkspaceStore.shared.read(location, engine: core)
        guard generation == projectGeneration, self.core === core else { return nil }
        workspaceState = loaded.state
        let saved: WorkbenchPosition? = if loaded.hasSavedState {
            WorkbenchPosition(projectID: location.projectId, trackID: workspaceState.trackId,
                              cueID: workspaceState.cueId, layerID: workspaceState.layerId,
                              time: workspaceState.position?.seconds ?? legacy?.time ?? 0)
        } else { nil }
        let position = restorePosition(saved ?? legacy)
        if !loaded.hasSavedState {
            workspaceState.disabledPreviewTrackIds = disabledPreviewTrackIDs.sorted()
            if let position { workspaceState.position = MediaTimestamp(seconds: position) }
        }
        applyWorkspaceState(workspaceState)
        workspaceRestoring = false
        canMigrateLegacyFollow = !loaded.hasSavedState
        if !loaded.hasSavedState {
            publishWorkspaceSelection()
            writeWorkspace(Set(ProjectWorkspaceState.Field.allCases))
        }
        return position
    }

    private func applyWorkspaceState(_ state: ProjectWorkspaceState) {
        workspaceState = state
        if let projectId = snapshot?.id {
            clipTrackState.visibility[projectId] = Set(state.disabledPreviewTrackIds)
        }
        media.setTransportLoop(state.loopPlayback)
        workspacePresentation = UUID()
    }

    private func scheduleWorkspaceSelection() {
        guard !workspaceRestoring, snapshot != nil else { return }
        workspaceSelectionWrite?.cancel()
        let generation = projectGeneration
        workspaceSelectionWrite = Task { [weak self] in
            guard let self, !Task.isCancelled, generation == projectGeneration else { return }
            publishWorkspaceSelection()
        }
    }

    private func publishWorkspaceSelection() {
        guard workspaceState.trackId != trackID || workspaceState.cueId != cueID || workspaceState.layerId != sceneLayerID else { return }
        workspaceState.trackId = trackID
        workspaceState.cueId = cueID
        workspaceState.layerId = sceneLayerID
        writeWorkspace([.trackId, .cueId, .layerId])
    }

    private func persistFullWorkspace() {
        workspaceState.trackId = trackID
        workspaceState.cueId = cueID
        workspaceState.layerId = sceneLayerID
        workspaceState.position = MediaTimestamp(seconds: projectTime)
        writeWorkspace(Set(ProjectWorkspaceState.Field.allCases))
    }

    func persistWorkspacePosition() {
        guard !workspaceRestoring, snapshot != nil else { return }
        let next = MediaTimestamp(seconds: projectTime)
        guard workspaceState.position != next else { return }
        workspaceState.position = next
        writeWorkspace([.position])
    }

    private func writeWorkspace(_ fields: Set<ProjectWorkspaceState.Field>) {
        guard !workspaceRestoring, let location = workspaceLocation(), let core else { return }
        let value = workspaceState
        let previous = workspaceWrite
        workspaceWrite = Task {
            await previous?.value
            await ProjectWorkspaceStore.shared.write(value, fields: fields, to: location, engine: core)
        }
    }

    func flushRecovery() {
        autosave?.cancel()
        autosave = nil
        persistWorkspacePosition()
        guard !isSavingProject, containsUnsavedWork else { return }
        do {
            try FileManager.default.createDirectory(at: recoveryEnvelopeURL.deletingLastPathComponent(), withIntermediateDirectories: true)
            let envelope = WorkbenchRecovery(version: 1, bytes: try engine().save(), drafts: subtitleDrafts,
                                             richDrafts: richDrafts, position: workspacePosition())
            try JSONEncoder().encode(envelope).write(to: recoveryEnvelopeURL, options: .atomic)
        } catch {
            show(error)
        }
    }

    func show(_ error: Error) {
        errorMessage = error.localizedDescription
    }

    @discardableResult
    func perform(_ command: EngineCommand, persist: Bool = true) -> Bool {
        var resolved = command
        resolved.directory = libraryDirectory.path
        return performSceneRequest(resolved, persist: persist)
    }

    @discardableResult
    func performSceneRequest(_ command: some Encodable, persist: Bool = true) -> Bool {
        guard !isSavingProject else { return false }
        do {
            let updated = try engine().apply(command)
            guard updated.clipEditRejected != true else { return false }
            refresh(updated)
            if persist {
                hasRecovery = true
                scheduleRecovery()
            }
            return true
        } catch {
            show(error)
            return false
        }
    }

    func refresh(_ snapshot: ProjectSnapshot, resetSelection: Bool = false) {
        self.snapshot = snapshot
        imageGrants.restore(snapshot: snapshot, directory: projectDirectoryURL, defaults: defaults)
        previewRevision &+= 1
        ProjectFontRegistry.register(project: projectURL, fonts: snapshot.fontPaths ?? [], library: libraryDirectory)
        if resetSelection {
            clipTrackState.clearClipSelection()
            unboundProjectTime = 0
            sceneLayerID = nil
            sceneRangeID = nil
            sceneTool = .inactive
            subtitleDrafts.removeAll()
            timingDrafts.removeAll()
            styleDrafts.removeAll()
            richSelections.removeAll()
            richDrafts.removeAll()
            projectedCues.removeAll()
            insertionStyles.removeAll()
        }
        if resetSelection || !snapshot.tracks.contains(where: { $0.id == trackID }) {
            trackID = snapshot.tracks.first?.id
        }
        if let sceneLayerID, snapshot.sceneTracks?.contains(where: { $0.clips.contains(where: { $0.id == sceneLayerID }) }) != true {
            self.sceneLayerID = nil
            sceneRangeID = nil
        }
        if sceneLayerID != nil {
            cueID = nil
        } else if resetSelection || track?.cues.contains(where: { $0.id == cueID }) != true {
            cueID = track?.cues.first?.id
        }
    }

    private static func namedStyles(in snapshot: ProjectSnapshot) -> [SubtitleStylePreset] {
        var names: Set<String> = []
        return snapshot.tracks.flatMap(\.cues).compactMap { cue in
            guard let name = cue.styleName, !name.isEmpty, let style = cue.style, names.insert(name).inserted else { return nil }
            return SubtitleStylePreset(id: "project:" + cue.id, name: name, style: style)
        }
    }

    func engine() throws -> EngineSession {
        guard let core else { throw EngineError(message: "核心尚未就绪。") }
        return core
    }

    func commitResourcePreparation(_ preparation: EngineSession, target: EngineSession, revision: UInt64, generation: UUID,
                                   destination: URL, access: URL?) async throws {
        try Task.checkCancellation()
        guard !isSavingProject, try engine() === target, generation == projectGeneration, openingProjectURL == nil,
              revision == previewRevision, !hasSubtitleDrafts else {
            throw EngineError(message: "工程内容已变化，请重新选择。")
        }
        isSavingProject = true
        defer { isSavingProject = false }
        let updated = try await Task.detached(priority: .userInitiated) {
            let scope = access.map(ScopedFileAccess.init)
            defer { withExtendedLifetime(scope) {} }
            var error: NSError?
            var result: Result<ProjectSnapshot, Error>?
            NSFileCoordinator().coordinate(writingItemAt: destination, options: .forMerging, error: &error) { _ in
                result = Result { try target.commitResources(from: preparation) }
            }
            if let error { throw error }
            guard let result else { throw CocoaError(.fileWriteUnknown) }
            return try result.get()
        }.value
        refresh(updated)
        hasRecovery = true
        scheduleRecovery()
    }

    private func coordinatedRead(_ url: URL) throws -> Data {
        try withAccess(url) {
            var coordinationError: NSError?
            var readResult: Result<Data, Error>?
            NSFileCoordinator().coordinate(readingItemAt: url, options: [], error: &coordinationError) { url in
                readResult = Result { try Data(contentsOf: url) }
            }
            if let coordinationError { throw coordinationError }
            guard let readResult else { throw CocoaError(.fileReadUnknown) }
            return try readResult.get()
        }
    }

    private func openReferencedMedia(generation: UUID, restoreTime: Double?) async {
        guard let reference = snapshot?.media else {
            media.close()
            mediaIssue = nil
            if let restoreTime { seek(restoreTime) }
            return
        }
        let request = UUID()
        mediaGeneration = request
        let relativeURL = reference.relativePath.flatMap { path in
            path.isEmpty ? nil : (projectDirectoryGrant ?? projectDirectoryURL)?.appending(path: path)
        }
        var playbackError: Error?
        var accessError: Error?
        for candidate in mediaCandidates(relativeURL: relativeURL, externalPath: reference.externalPath) {
            guard request == mediaGeneration, generation == projectGeneration, !Task.isCancelled else { return }
            do {
                try await Task.detached(priority: .userInitiated) {
                    try WorkbenchProjectStorage.checkMediaAccess(candidate)
                }.value
            } catch {
                accessError = accessError ?? error
                continue
            }
            guard request == mediaGeneration, generation == projectGeneration, !Task.isCancelled else { return }
            do {
                let prepared = try await media.prepareOpen(url: candidate, videoIndex: reference.videoStreamIndex,
                                                           audioIndex: reference.audioStreamIndex, useProjectSelection: true)
                guard request == mediaGeneration, generation == projectGeneration, !Task.isCancelled else { return }
                media.adopt(prepared)
                storeMediaBookmark(candidate)
                mediaIssue = nil
                seek(restoreTime ?? cue?.start.seconds ?? 0)
                return
            } catch is CancellationError {
                return
            } catch {
                playbackError = error
                if relativeURL != nil { break }
            }
        }
        guard request == mediaGeneration, generation == projectGeneration, !Task.isCancelled else { return }
        media.close()
        if let restoreTime { seek(restoreTime) }
        if let playbackError {
            mediaIssue = .relink(playbackError.localizedDescription)
        } else if relativeURL != nil, let path = reference.relativePath {
            if projectDirectoryGrant == nil {
                mediaIssue = .projectFolder(path)
            } else {
                let message = String(localized: "无法读取工程文件夹中的「\(path)」。")
                mediaIssue = .relink([message, accessError?.localizedDescription].compactMap { $0 }.joined(separator: "\n"))
            }
        } else {
            mediaIssue = .relink(accessError?.localizedDescription ?? String(localized: "找不到工程关联媒体，请重新连接媒体。"))
        }
    }

    private func mediaCandidates(relativeURL: URL?, externalPath: String?) -> [URL] {
        let bookmark = mediaBookmarkKey.flatMap { WorkbenchProjectStorage.resolve(defaults.data(forKey: $0))?.url }
        guard let relativeURL else {
            let external = externalPath.flatMap { $0.hasPrefix("/") ? URL(fileURLWithPath: $0) : nil }
            return [bookmark, external].compactMap { $0 }
        }
        if let bookmark {
            return WorkbenchProjectStorage.sameLocation(bookmark, relativeURL)
                ? [bookmark, relativeURL] : [relativeURL, bookmark]
        }
        if let key = legacyMediaBookmarkKey, let old = WorkbenchProjectStorage.resolve(defaults.data(forKey: key)),
           WorkbenchProjectStorage.sameLocation(old.url, relativeURL) {
            return [old.url, relativeURL]
        }
        return [relativeURL]
    }

    private func workspacePosition() -> WorkbenchPosition? {
        guard let projectID = snapshot?.id else { return nil }
        return WorkbenchPosition(projectID: projectID, trackID: trackID, cueID: cueID, layerID: sceneLayerID,
                                 time: projectTime)
    }

    private func restorePosition(_ saved: WorkbenchPosition?) -> Double? {
        guard let saved, saved.projectID == snapshot?.id else { return nil }
        if let tracks = snapshot?.sceneTracks, let id = saved.layerID,
           let track = tracks.first(where: { $0.clips.contains { $0.id == id } }) {
            trackID = track.id
            cueID = nil
            sceneLayerID = id
        } else if let track = snapshot?.tracks.first(where: { $0.id == saved.trackID }) {
            trackID = track.id
            cueID = track.cues.first(where: { $0.id == saved.cueID })?.id ?? track.cues.first?.id
        }
        return saved.time.isFinite ? saved.time : nil
    }

    private func readRecovery() throws -> WorkbenchRecovery {
        if FileManager.default.fileExists(atPath: recoveryEnvelopeURL.path) {
            let envelope = try JSONDecoder().decode(WorkbenchRecovery.self, from: Data(contentsOf: recoveryEnvelopeURL))
            guard envelope.version == 1 else { throw CocoaError(.fileReadCorruptFile) }
            return envelope
        }
        let bytes = try Data(contentsOf: recoveryURL)
        let drafts = (try? JSONDecoder().decode([String: String].self, from: Data(contentsOf: recoveryDraftURL))) ?? [:]
        return WorkbenchRecovery(version: 1, bytes: bytes, drafts: drafts, position: nil)
    }

    private func clearRecovery() {
        hasRecovery = false
        autosave?.cancel()
        recoveryDate = nil
        for url in [recoveryEnvelopeURL, recoveryURL, recoveryDraftURL] {
            try? FileManager.default.removeItem(at: url)
        }
    }

    private var recoveryDraftURL: URL {
        recoveryURL.deletingPathExtension().appendingPathExtension("draft.json")
    }

    private func scheduleRecovery() {
        autosave?.cancel()
        autosave = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(350))
            guard !Task.isCancelled else { return }
            self?.flushRecovery()
        }
    }

    private func setProjectDirectoryGrant(_ url: URL?) {
        projectDirectoryToAuthorize = nil
        projectDirectoryGrant = url
        projectFolderScope = url.map(ScopedFileAccess.init)
    }

    private func matchingProjectDirectoryGrant(for file: URL?) -> URL? {
        guard let directory = file?.deletingLastPathComponent() else { return nil }
        for key in [directoryBookmarkKey(for: directory), projectDirectoryBookmarkKey] {
            if let grant = WorkbenchProjectStorage.resolve(defaults.data(forKey: key)),
               WorkbenchProjectStorage.sameLocation(directory, grant.url) {
                return grant.url
            }
        }
        return nil
    }

    private func storeProjectBookmark(_ url: URL, replacing previousPath: String? = nil) {
        defaults.set(url.path, forKey: projectPathKey)
        let bookmark = WorkbenchProjectStorage.bookmark(url)
        defaults.set(bookmark, forKey: projectBookmarkKey)
        recentProjects.record(url, bookmark: bookmark, replacing: previousPath)
        let directoryBookmark = projectDirectoryGrant.flatMap(WorkbenchProjectStorage.bookmark)
        defaults.set(directoryBookmark, forKey: projectDirectoryBookmarkKey)
        if let directory = projectDirectoryGrant, let directoryBookmark {
            defaults.set(directoryBookmark, forKey: directoryBookmarkKey(for: directory))
        }
    }

    private func directoryBookmarkKey(for directory: URL) -> String {
        "projectFolder." + directoryIdentifier(directory)
    }

    private func directoryIdentifier(_ directory: URL) -> String {
        let path = directory.standardizedFileURL.resolvingSymlinksInPath().path
        return SHA256.hash(data: Data(path.utf8)).map { String(format: "%02x", $0) }.joined()
    }

    private func storeMediaBookmark(_ url: URL) {
        guard let mediaBookmarkKey, let data = WorkbenchProjectStorage.bookmark(url) else { return }
        defaults.set(data, forKey: mediaBookmarkKey)
    }

    private var mediaBookmarkKey: String? {
        guard let key = legacyMediaBookmarkKey else { return nil }
        guard let path = snapshot?.media?.relativePath, !path.isEmpty, let projectDirectoryURL else { return key }
        return key + "." + directoryIdentifier(projectDirectoryURL)
    }

    private var legacyMediaBookmarkKey: String? {
        guard let snapshot, let media = snapshot.media, let mediaID = media.assetId else { return nil }
        let identity = [snapshot.id, mediaID, media.relativePath ?? "", media.externalPath ?? "",
                        media.videoStreamIndex.map { String($0) } ?? "-", media.audioStreamIndex.map { String($0) } ?? "-"]
        guard let data = try? JSONEncoder().encode(identity) else { return nil }
        let digest = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        return "projectMedia.v2.\(digest)"
    }

    private func withAccess<T>(_ url: URL, _ work: () throws -> T) rethrows -> T {
        let access = ScopedFileAccess(url)
        return try withExtendedLifetime(access, work)
    }
}
