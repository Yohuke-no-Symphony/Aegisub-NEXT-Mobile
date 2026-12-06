import Foundation

extension WorkbenchSession {
    var selectedSceneLayerID: String? { sceneLayerID ?? cue?.layerId }

    var selectedSceneClip: SceneTimelineClip? {
        guard let selectedSceneLayerID else { return nil }
        return sceneClip(id: selectedSceneLayerID)
    }

    func sceneClip(id: String) -> SceneTimelineClip? {
        snapshot?.sceneTracks?.lazy.flatMap(\.clips).first { $0.id == id }
    }

    func selectSceneClip(_ clip: SceneTimelineClip, seekToStart: Bool = true) {
        if selectedSceneLayerID != clip.id {
            sceneRangeID = nil
        }
        trackID = clip.trackId
        cueID = clip.subtitleId
        sceneLayerID = clip.subtitleId == nil ? clip.id : nil
        if seekToStart { seek(clip.start.seconds) }
    }

    func toggleMaskTool(_ tool: SceneCanvasTool) {
        if sceneTool == tool {
            sceneTool = .inactive
            return
        }
        guard let clip = selectedSceneClip, clip.subtitleId != nil else { return }
        guard visiblePreviewTrackIDs?.contains(clip.trackId) != false else {
            errorMessage = String(localized: "请先显示所选字幕轨道。", locale: MobileSettings.shared.locale)
            return
        }
        if media.isPlaying { media.pause() }
        if projectTime < clip.start.seconds || projectTime >= clip.end.seconds {
            let lower = max(clip.start.seconds, media.sourceURL == nil ? 0 : -playbackOffset)
            let upper = min(clip.end.seconds, media.sourceURL == nil ? timelineDuration : media.duration - playbackOffset)
            guard lower < upper else {
                errorMessage = String(localized: "所选字幕位于媒体可预览范围外。", locale: MobileSettings.shared.locale)
                return
            }
            let time = (lower * 1_000_000).rounded(.up) / 1_000_000
            seek(time < upper ? time : (lower + upper) / 2)
        }
        sceneTool = tool
    }

    func selectMaskNode(_ id: String?, in mask: SceneMask?) {
        let contour = mask?.contours.first { row in row.nodes.contains { $0.id == id } }
            ?? mask?.contours.first { $0.id == maskContourID } ?? mask?.contours.first
        maskContourID = contour?.id
        maskNodeID = contour?.nodes.first { $0.id == id }?.id ?? contour?.nodes.first?.id
    }

    func sceneDetails(state: String = "NORMAL") throws -> SceneDetails? {
        guard let layer = selectedSceneLayerID else { return nil }
        return try engine().query(SceneCommand(kind: "sceneDetails", layerId: layer, rangeId: sceneRangeID,
                                               state: state, time: MediaTimestamp(seconds: projectTime)), as: SceneDetails.self)
    }

    func sceneGeometry(at point: ScenePointValue? = nil) throws -> SceneGeometry {
        let accessURL = projectDirectoryAccessURL
        let scoped = accessURL?.startAccessingSecurityScopedResource() == true
        defer {
            if scoped { accessURL?.stopAccessingSecurityScopedResource() }
        }
        return try engine().query(ScenePreviewGeometryRequest(projectDirectory: projectDirectoryURL?.path,
                                                             layerId: selectedSceneLayerID, rangeId: sceneRangeID,
                                                             time: MediaTimestamp(seconds: projectTime), point: point,
                                                             ids: visiblePreviewTrackIDs?.sorted()), as: SceneGeometry.self)
    }

    @discardableResult
    func sceneEdit(_ request: SceneCommand) -> Bool {
        var command = request
        command.directory = libraryDirectory.path
        command.layerId = command.layerId ?? selectedSceneLayerID
        return performSceneRequest(command)
    }

    @discardableResult
    func updateSceneProperty(_ target: SceneProperty, values: [Double], time: MediaTimestamp? = nil, curves: [SceneCurve]? = nil) -> Bool {
        sceneEdit(SceneCommand(kind: "sceneProperty", nodeId: target.nodeId, rangeId: target.rangeId, state: target.state,
                               property: target.property, time: time, values: values, curves: curves))
    }

    @discardableResult
    func addSceneKeyframeAtPlayhead(_ target: SceneProperty, values: [Double]) -> MediaTimestamp? {
        guard let clip = selectedSceneClip else { return nil }
        let seconds = min(clip.end.seconds, max(clip.start.seconds, projectTime))
        let time = target.keys.first { $0.time.seconds == seconds }?.time
            ?? [clip.start, clip.end].first { $0.seconds == seconds } ?? MediaTimestamp(seconds: seconds)
        return updateSceneProperty(target, values: values, time: time) ? time : nil
    }

    func moveSceneKeyframe(_ marker: SceneTimelineMarker, clipID: String, to time: MediaTimestamp) {
        if sceneEdit(SceneCommand(kind: "sceneMoveKey", layerId: clipID, nodeId: marker.nodeId, rangeId: marker.rangeId,
                                  state: marker.state, property: marker.property, time: marker.time, newTime: time)) {
            seek(time.seconds)
        }
    }

    func addSceneShape(_ shape: String, name: String) {
        let start = max(0, projectTime)
        let mediaEnd = media.duration - playbackOffset
        let end = mediaEnd > start ? min(mediaEnd, start + 2) : start + 2
        let id = UUID().uuidString.lowercased()
        if sceneEdit(SceneCommand(kind: "sceneCreateShape", layerId: id, trackId: trackID,
                                  start: MediaTimestamp(seconds: start), end: MediaTimestamp(seconds: end), shape: shape, name: name)),
           let clip = sceneClip(id: id) {
            selectSceneClip(clip, seekToStart: false)
            sceneTool = .select
        }
    }

    func createSceneTextRange() {
        guard let cue else { return }
        let range = richSelection(for: cue)
        guard range.location != NSNotFound, range.length > 0 else { return }
        let rangeID = UUID().uuidString.lowercased()
        if sceneEdit(SceneCommand(kind: "sceneSetRange", subtitleId: cue.id, rangeId: rangeID,
                                  startIndex: range.location, length: range.length)) {
            sceneRangeID = rangeID
        }
    }
}
