import Foundation

struct PastedClips: Decodable {
    let primaryId: String
    let layerIds: [String]
}

struct ClipTrackWorkspace {
    var timelineSeekGeneration = 0
    var timelineHasKeyboardFocus = false
    var clipboardProjectID: String?
    var clipboardEngine: ObjectIdentifier?
    var selectionProjectID: String?
    var selectionPrimaryID: String?
    var selectedLayerIDs = Set<String>()
    var visibility: [String: Set<String>] = [:]
    var pasteGeneration = 0

    mutating func clearClipSelection() {
        selectionProjectID = nil
        selectionPrimaryID = nil
        selectedLayerIDs = []
    }
}

struct TrackManagementTarget: Identifiable {
    let projectID: String
    let id: String
    let name: String
    let index: Int
    let trackCount: Int
    let clipCount: Int
    let isVisible: Bool
}

extension WorkbenchSession {
    var canSeekSelectedClipBoundary: Bool {
        !isSavingProject && (selectedSceneClip != nil || cue != nil)
    }

    func seekSelectedClipBoundary(_ command: MobileShortcut) {
        guard canSeekSelectedClipBoundary else { return }
        let target: MediaTimestamp?
        switch command {
        case .seekClipStart: target = selectedSceneClip?.start ?? cue?.start
        case .seekClipEnd: target = selectedSceneClip?.end ?? cue?.end
        default: return
        }
        if let target {
            seek(target.seconds)
            clipTrackState.timelineSeekGeneration &+= 1
        }
    }

    var defaultExportTrackIDs: Set<String> {
        guard let snapshot else { return [] }
        return Set(snapshot.tracks.map(\.id)).subtracting(disabledPreviewTrackIDs)
    }

    var visiblePreviewTrackIDs: Set<String>? {
        disabledPreviewTrackIDs.isEmpty ? nil : defaultExportTrackIDs
    }

    var disabledPreviewTrackIDs: Set<String> {
        guard let snapshot else { return [] }
        let key = clipTrackVisibilityKey(for: snapshot.id)
        let stored = clipTrackState.visibility[snapshot.id] ?? Set(defaults.stringArray(forKey: key) ?? [])
        return stored.intersection(snapshot.tracks.map(\.id))
    }

    var selectedTimelineClipIDs: Set<String> {
        guard let snapshot, let primary = selectedSceneLayerID else { return [] }
        if clipTrackState.selectionProjectID == snapshot.id, clipTrackState.selectionPrimaryID == primary {
            let present = Set(snapshot.sceneTracks?.flatMap(\.clips).map(\.id) ?? [])
            return clipTrackState.selectedLayerIDs.intersection(present).union([primary])
        }
        return [primary]
    }

    func rememberClipSelection(_ ids: Set<String>, primary: String?) {
        guard let doc = snapshot?.id, let primary, ids.contains(primary) else {
            clipTrackState.clearClipSelection()
            return
        }
        clipTrackState.selectionProjectID = doc
        clipTrackState.selectionPrimaryID = primary
        clipTrackState.selectedLayerIDs = ids
    }

    var canPasteClips: Bool {
        guard !isSavingProject, let snapshot, let core = try? engine() else { return false }
        return clipTrackState.clipboardProjectID == snapshot.id && clipTrackState.clipboardEngine == ObjectIdentifier(core) &&
            (snapshot.tracks.contains { $0.id == trackID })
    }

    @discardableResult
    func copyClips(_ ids: Set<String>, primary: String, referenceTrackID: String?) -> Bool {
        guard !isSavingProject, ids.contains(primary), let snapshot else { return false }
        let selected = snapshot.tracks.flatMap(\.cues).filter { ids.contains($0.layerId) }
        let drafts = Dictionary(uniqueKeysWithValues: selected.compactMap { cue -> (String, String)? in
            let draft = draftText(for: cue)
            return richDrafts[cue.id] == nil && draft.utf16.elementsEqual(cue.text.utf16) ? nil : (cue.id, draft)
        })
        var command = EngineCommand(kind: "copyClips", id: primary, trackId: referenceTrackID, ids: ids.sorted())
        if !drafts.isEmpty {
            command.drafts = drafts
            command.richDrafts = richDrafts.filter { drafts[$0.key] != nil }
        }
        do {
            let core = try engine()
            let result = try core.request(command)
            let metadata = try JSONDecoder().decode(ClipClipboardMetadata.self, from: result)
            clipTrackState.clipboardProjectID = metadata.projectId
            clipTrackState.clipboardEngine = ObjectIdentifier(core)
            return true
        } catch {
            show(error)
            return false
        }
    }

    @discardableResult
    func removeClips(_ ids: Set<String>) -> Bool {
        guard !ids.isEmpty, let snapshot else { return false }
        let selectedCues = snapshot.tracks.flatMap(\.cues).filter { ids.contains($0.layerId) }
        guard perform(EngineCommand(kind: "removeClips", ids: ids.sorted())) else { return false }
        for cue in selectedCues where richDrafts[cue.id] != nil || !draftText(for: cue).utf16.elementsEqual(cue.text.utf16) {
            setDraftText(cue.text, for: cue)
        }
        if !clipTrackState.selectedLayerIDs.isDisjoint(with: ids) {
            clipTrackState.clearClipSelection()
        }
        return true
    }

    @discardableResult
    func pasteClips(in targetTrackID: String? = nil) -> Bool {
        guard canPasteClips else { return false }
        var command = EngineCommand(kind: "pasteClips", trackId: targetTrackID ?? trackID)
        command.time = MediaTimestamp(seconds: max(0, projectTime))
        guard perform(command), let pasted = snapshot?.pastedClips, let primary = sceneClip(id: pasted.primaryId) else {
            return false
        }
        selectSceneClip(primary, seekToStart: false)
        rememberClipSelection(Set(pasted.layerIds), primary: primary.id)
        clipTrackState.pasteGeneration &+= 1
        return true
    }

    func trackManagementTarget(_ id: String) -> TrackManagementTarget? {
        guard let snapshot, let index = snapshot.tracks.firstIndex(where: { $0.id == id }) else { return nil }
        let track = snapshot.tracks[index]
        let count = snapshot.sceneTracks?.first(where: { $0.id == id })?.clips.count ?? track.cues.count
        return TrackManagementTarget(projectID: snapshot.id, id: id, name: track.name, index: index,
                                     trackCount: snapshot.tracks.count, clipCount: count,
                                     isVisible: !disabledPreviewTrackIDs.contains(id))
    }

    @discardableResult
    func renameTrack(_ target: TrackManagementTarget, to value: String) -> Bool {
        let name = value.trimmingCharacters(in: .whitespacesAndNewlines)
        guard snapshot?.id == target.projectID, !name.isEmpty else { return false }
        guard trackManagementTarget(target.id)?.name != name else { return true }
        return perform(EngineCommand(kind: "renameTrack", trackId: target.id, name: name))
    }

    func moveTrack(_ target: TrackManagementTarget, by offset: Int) {
        guard snapshot?.id == target.projectID, let current = trackManagementTarget(target.id) else { return }
        let index = current.index + offset
        guard (0..<current.trackCount).contains(index) else { return }
        var command = EngineCommand(kind: "moveTrack", trackId: target.id)
        command.index = index
        perform(command)
    }

    func setTrackVisibility(_ target: TrackManagementTarget, visible: Bool) {
        guard let projectID = snapshot?.id, projectID == target.projectID,
              trackManagementTarget(target.id) != nil else { return }
        let key = clipTrackVisibilityKey(for: projectID)
        var disabled = clipTrackState.visibility[projectID] ?? Set(defaults.stringArray(forKey: key) ?? [])
        if visible { disabled.remove(target.id) }
        else { disabled.insert(target.id) }
        clipTrackState.visibility[projectID] = disabled
        setWorkspaceDisabledTracks(disabled)
    }

    func removeTrack(_ target: TrackManagementTarget) {
        guard snapshot?.id == target.projectID, let current = trackManagementTarget(target.id) else { return }
        guard current.clipCount == target.clipCount else {
            errorMessage = String(localized: "轨道片段数已经改变，请重新确认删除。")
            return
        }
        let removedDrafts = (snapshot?.tracks.first(where: { $0.id == target.id })?.cues ?? []).filter {
            richDrafts[$0.id] != nil || !draftText(for: $0).utf16.elementsEqual($0.text.utf16)
        }
        if perform(EngineCommand(kind: "removeTrack", trackId: target.id)) {
            for cue in removedDrafts { setDraftText(cue.text, for: cue) }
        }
    }

    private func clipTrackVisibilityKey(for projectID: String) -> String {
        "trackVisibility.\(windowID).\(projectID)"
    }
}

private struct ClipClipboardMetadata: Decodable {
    let projectId: String
}
