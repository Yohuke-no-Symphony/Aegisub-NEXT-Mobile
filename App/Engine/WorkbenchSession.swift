import Foundation
import Observation

@MainActor
@Observable
final class WorkbenchSession {
    private(set) var snapshot: ProjectSnapshot?
    private(set) var projectURL: URL?
    private(set) var recoveryDate: Date?
    private(set) var previewRevision: UInt64 = 0
    var trackID: String?
    var cueID: String?
    var errorMessage: String?
    let media = MediaSession()

    private var core: EngineSession?
    private var windowID = ""
    private var autosave: Task<Void, Never>?
    private var hasRecovery = false
    private var subtitleDrafts: [String: String] = [:]
    private var projectStyles: [SubtitleStylePreset] = []
    private var timingDrafts: [String: CueTimingDraft] = [:]
    private var styleDrafts: [String: SubtitleAppearance] = [:]
    private var richSelections: [String: NSRange] = [:]

    var track: SubtitleTrack? {
        snapshot?.tracks.first { $0.id == trackID } ?? snapshot?.tracks.first
    }

    var cue: SubtitleCue? {
        track?.cues.first { $0.id == cueID }
    }

    var containsUnsavedWork: Bool {
        hasRecovery || !subtitleDrafts.isEmpty
    }

    var availableStyles: [SubtitleStylePreset] {
        projectStyles + (snapshot?.stylePresets ?? [])
    }

    var availableEffects: [SubtitleEffectPreset] {
        guard let snapshot else { return [] }
        let library = snapshot.effectPresets ?? []
        var names = Set(library.map(\.name))
        let project = snapshot.tracks.flatMap(\.cues).flatMap { $0.effects ?? [] }.compactMap { item -> SubtitleEffectPreset? in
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
        return name.isEmpty || name == "Untitled" ? "无标题工程" : name
    }

    var projectTime: Double {
        media.timeSeconds - playbackOffset
    }

    var playbackOffset: Double {
        snapshot?.media?.playbackOrigin?.seconds ?? 0
    }

    var timelineDuration: Double {
        let cueEnd = snapshot?.tracks.flatMap(\.cues).map(\.end.seconds).max() ?? 0
        return max(10, media.duration - playbackOffset, cueEnd)
    }

    var directory: URL {
        URL.applicationSupportDirectory.appending(path: "AegiNext")
    }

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

    func imageProvider(trackIDs: Set<String>? = nil, frozen: Bool = false) throws -> SubtitleImageProvider? {
        guard let snapshot, let core, core.hasSharedRenderer else { return nil }
        let allTracks = Set(snapshot.tracks.map(\.id))
        let subset = trackIDs.map { $0.intersection(allTracks) }
        if let subset, subset != allTracks, subset.count != 1 { return nil }
        let singleTrack = subset == allTracks ? nil : subset?.first
        let renderingCore: EngineSession
        if frozen {
            renderingCore = try EngineSession()
            _ = try renderingCore.open(core.save())
            _ = try renderingCore.state(library: libraryDirectory)
        } else {
            renderingCore = core
        }
        let width = snapshot.width
        let height = snapshot.height
        let offset = playbackOffset
        let project = projectURL
        return { time in
            let scope = project?.startAccessingSecurityScopedResource() == true
            defer { if scope { project?.stopAccessingSecurityScopedResource() } }
            return try renderingCore.render(seconds: time - offset, width: width, height: height,
                                            projectDirectory: project?.deletingLastPathComponent().path,
                                            trackID: singleTrack)
        }
    }

    func begin(windowID: String) async {
        guard core == nil else { return }
        self.windowID = windowID
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            try FileManager.default.createDirectory(at: libraryDirectory, withIntermediateDirectories: true)
            core = try EngineSession()
            if FileManager.default.fileExists(atPath: recoveryURL.path) {
                let bytes = try Data(contentsOf: recoveryURL)
                _ = try engine().open(bytes)
                hasRecovery = true
                if let data = try? Data(contentsOf: recoveryDraftURL) {
                    subtitleDrafts = (try? JSONDecoder().decode([String: String].self, from: data)) ?? [:]
                }
                recoveryDate = try? recoveryURL.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate
                projectURL = loadProjectBookmark()
                let restored = try engine().state(library: libraryDirectory)
                captureProjectStyles(restored)
                refresh(restored)
                await openReferencedMedia()
            } else {
                refresh(try engine().state(library: libraryDirectory))
            }
        } catch {
            show(error)
        }
    }

    func openProject(_ url: URL) async {
        do {
            let bytes = try coordinatedRead(url)
            let opened = try engine().open(bytes)
            projectURL = url
            storeProjectBookmark(url)
            clearRecovery()
            captureProjectStyles(opened)
            refresh(opened, resetSelection: true)
            refresh(try engine().state(library: libraryDirectory))
            await openReferencedMedia()
        } catch {
            show(error)
        }
    }

    func resetProject() async {
        do {
            core = try EngineSession()
            projectURL = nil
            storeProjectBookmark(nil)
            clearRecovery()
            projectStyles = []
            refresh(try engine().state(library: libraryDirectory), resetSelection: true)
            await openReferencedMedia()
        } catch {
            show(error)
        }
    }

    func importStyles(_ url: URL) {
        withAccess(url) {
            do {
                let bytes = try coordinatedRead(url)
                let location = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
                try FileManager.default.createDirectory(at: location, withIntermediateDirectories: true)
                defer { try? FileManager.default.removeItem(at: location) }
                let input = location.appending(path: url.lastPathComponent)
                try bytes.write(to: input)
                var command = EngineCommand(kind: "importStyles")
                command.path = input.path
                perform(command, persist: false)
            } catch {
                show(error)
            }
        }
    }

    func openMedia(_ url: URL) async {
        do {
            try await media.open(url: url)
            var command = EngineCommand(kind: "bindMedia")
            command.path = url.path
            command.projectPath = projectURL?.path
            command.audioOnly = media.isAudioOnly
            perform(command)
            storeMediaBookmark(url)
        } catch {
            show(error)
        }
    }

    func select(track: SubtitleTrack) {
        trackID = track.id
        if !track.cues.contains(where: { $0.id == cueID }) {
            cueID = track.cues.first?.id
        }
    }

    func select(cue: SubtitleCue, track: SubtitleTrack) {
        trackID = track.id
        cueID = cue.id
        seek(cue.start.seconds)
    }

    func seek(_ time: Double) {
        media.seek(to: max(0, time + playbackOffset))
    }

    func addCue(start: Double? = nil, end: Double? = nil, text: String = "") {
        let begin = max(0, start ?? projectTime)
        var command = EngineCommand(kind: "appendCue")
        command.trackId = track?.id
        command.text = text
        command.start = MediaTimestamp(seconds: begin)
        command.end = MediaTimestamp(seconds: end ?? begin + 2)
        let previous = Set(track?.cues.map(\.id) ?? [])
        if perform(command), let created = track?.cues.first(where: { !previous.contains($0.id) }) {
            cueID = created.id
        }
    }

    func replaceText(_ text: String, cue: SubtitleCue) -> Bool {
        guard text != cue.text else { return true }
        var command = EngineCommand(kind: "replaceText")
        command.id = cue.id
        command.layerId = cue.layerId
        command.text = text
        if perform(command) {
            subtitleDrafts.removeValue(forKey: cue.id)
            return true
        }
        return false
    }

    func draftText(for cue: SubtitleCue) -> String {
        subtitleDrafts[cue.id] ?? cue.text
    }

    func setDraftText(_ value: String, for cue: SubtitleCue) {
        subtitleDrafts[cue.id] = value == cue.text ? nil : value
        scheduleRecovery()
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
        if perform(command) { subtitleDrafts.removeValue(forKey: cue.id) }
    }

    func updateTiming(cue: SubtitleCue, start: MediaTimestamp, end: MediaTimestamp) {
        guard start.seconds >= 0, end.seconds > start.seconds else {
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

    func setStyle(_ style: SubtitleAppearance, cue: SubtitleCue) {
        var command = EngineCommand(kind: "applyStyle")
        command.id = cue.id
        command.style = style
        if perform(command) { styleDrafts.removeValue(forKey: cue.id) }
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

    func saveStyle(_ name: String, cue: SubtitleCue) {
        var command = EngineCommand(kind: "saveStyle")
        command.name = name
        command.id = cue.id
        perform(command, persist: false)
    }

    func removeStyle(_ preset: SubtitleStylePreset) {
        var command = EngineCommand(kind: "removeStyle")
        command.presetId = preset.id
        perform(command, persist: false)
    }

    func applyEffect(_ preset: SubtitleEffectPreset, cue: SubtitleCue) {
        var command = EngineCommand(kind: "applyEffect")
        command.layerId = cue.layerId
        command.presetId = preset.id.hasPrefix("project:") ? nil : preset.id
        command.name = preset.name
        command.source = preset.source
        perform(command)
    }

    func saveEffect(_ name: String, source: String) {
        var command = EngineCommand(kind: "saveEffect")
        command.name = name
        command.source = source
        perform(command, persist: false)
    }

    func removeEffectPreset(_ preset: SubtitleEffectPreset) {
        var command = EngineCommand(kind: "removeEffectPreset")
        command.presetId = preset.id
        perform(command, persist: false)
    }

    func updateEffect(cue: SubtitleCue, effect: SubtitleEffect, start: MediaTimestamp, end: MediaTimestamp,
                      enabled: Bool, parameters: [String: EngineScalar]) {
        guard start.seconds >= 0, end.seconds > start.seconds else {
            errorMessage = "特效终点必须晚于起点。"
            return
        }
        var command = EngineCommand(kind: "updateEffect")
        command.layerId = cue.layerId
        command.effectId = effect.id
        command.start = start
        command.end = end
        command.isEnabled = enabled
        command.parameters = parameters
        perform(command)
    }

    func removeEffect(_ effect: SubtitleEffect, cue: SubtitleCue) {
        var command = EngineCommand(kind: "removeEffect")
        command.layerId = cue.layerId
        command.effectId = effect.id
        perform(command)
    }

    func undo() {
        perform(EngineCommand(kind: "undo"))
    }

    func redo() {
        perform(EngineCommand(kind: "redo"))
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
        var command = EngineCommand(kind: "exportAss")
        command.trackId = track?.id
        return try engine().request(command)
    }

    func saveToOriginal() throws {
        guard let projectURL else { return }
        let bytes = try bytes()
        try withAccess(projectURL) {
            var coordinationError: NSError?
            var writeResult: Result<Void, Error>?
            NSFileCoordinator().coordinate(writingItemAt: projectURL, options: .forReplacing, error: &coordinationError) { url in
                writeResult = Result { try bytes.write(to: url, options: .atomic) }
            }
            if let coordinationError { throw coordinationError }
            guard let writeResult else { throw CocoaError(.fileWriteUnknown) }
            try writeResult.get()
        }
        clearRecovery()
    }

    func setSavedURL(_ url: URL) {
        projectURL = url
        storeProjectBookmark(url)
        if let source = media.sourceURL { storeMediaBookmark(source) }
        clearRecovery()
    }

    func flushRecovery() {
        autosave?.cancel()
        autosave = nil
        guard containsUnsavedWork else { return }
        do {
            try FileManager.default.createDirectory(at: recoveryURL.deletingLastPathComponent(), withIntermediateDirectories: true)
            try engine().save().write(to: recoveryURL, options: .atomic)
            try JSONEncoder().encode(subtitleDrafts).write(to: recoveryDraftURL, options: .atomic)
        } catch {
            show(error)
        }
    }

    func show(_ error: Error) {
        errorMessage = error.localizedDescription
    }

    @discardableResult
    private func perform(_ command: EngineCommand, persist: Bool = true) -> Bool {
        do {
            var resolved = command
            resolved.directory = libraryDirectory.path
            refresh(try engine().apply(resolved))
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

    private func refresh(_ snapshot: ProjectSnapshot, resetSelection: Bool = false) {
        self.snapshot = snapshot
        previewRevision &+= 1
        ProjectFontRegistry.register(project: projectURL, fonts: snapshot.fontPaths ?? [], library: libraryDirectory)
        if resetSelection {
            subtitleDrafts.removeAll()
            timingDrafts.removeAll()
            styleDrafts.removeAll()
            richSelections.removeAll()
        }
        if resetSelection || !snapshot.tracks.contains(where: { $0.id == trackID }) {
            trackID = snapshot.tracks.first?.id
        }
        if resetSelection || track?.cues.contains(where: { $0.id == cueID }) != true {
            cueID = track?.cues.first?.id
        }
    }

    private func captureProjectStyles(_ snapshot: ProjectSnapshot) {
        var names: Set<String> = []
        projectStyles = snapshot.tracks.flatMap(\.cues).compactMap { cue in
            guard let name = cue.styleName, !name.isEmpty, let style = cue.style, names.insert(name).inserted else { return nil }
            return SubtitleStylePreset(id: "project:" + cue.id, name: name, style: style)
        }
    }

    private func engine() throws -> EngineSession {
        guard let core else { throw EngineError(message: "核心尚未就绪。") }
        return core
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

    private func openReferencedMedia() async {
        guard let reference = snapshot?.media else {
            media.close()
            return
        }
        var candidates: [URL] = []
        if let url = loadMediaBookmark() {
            candidates.append(url)
        }
        if let relativePath = reference.relativePath, !relativePath.isEmpty, let projectURL {
            candidates.append(projectURL.deletingLastPathComponent().appending(path: relativePath))
        }
        if let path = reference.externalPath, path.hasPrefix("/") {
            candidates.append(URL(fileURLWithPath: path))
        }
        for candidate in candidates {
            do {
                try await media.open(url: candidate)
                if let cue { seek(cue.start.seconds) }
                return
            } catch {
                continue
            }
        }
        media.close()
        errorMessage = "找不到工程关联媒体，可通过「工程 → 重新连接媒体」选择文件。"
    }

    private func clearRecovery() {
        hasRecovery = false
        autosave?.cancel()
        recoveryDate = nil
        try? FileManager.default.removeItem(at: recoveryURL)
        try? FileManager.default.removeItem(at: recoveryDraftURL)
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

    private func storeProjectBookmark(_ url: URL?) {
        let key = "projectBookmark.\(windowID)"
        guard let url else {
            UserDefaults.standard.removeObject(forKey: key)
            return
        }
        let data = withAccess(url) { try? url.bookmarkData() }
        UserDefaults.standard.set(data, forKey: key)
    }

    private func loadProjectBookmark() -> URL? {
        loadBookmark(key: "projectBookmark.\(windowID)")
    }

    private func storeMediaBookmark(_ url: URL) {
        let data = withAccess(url) { try? url.bookmarkData() }
        UserDefaults.standard.set(data, forKey: mediaBookmarkKey)
    }

    private func loadMediaBookmark() -> URL? {
        loadBookmark(key: mediaBookmarkKey)
    }

    private var mediaBookmarkKey: String {
        "projectMedia.\(projectURL?.absoluteString ?? windowID)"
    }

    private func loadBookmark(key: String) -> URL? {
        guard let data = UserDefaults.standard.data(forKey: key) else { return nil }
        var stale = false
        return try? URL(resolvingBookmarkData: data, bookmarkDataIsStale: &stale)
    }

    private func withAccess<T>(_ url: URL, _ work: () throws -> T) rethrows -> T {
        let accessing = url.startAccessingSecurityScopedResource()
        defer { if accessing { url.stopAccessingSecurityScopedResource() } }
        return try work()
    }
}
