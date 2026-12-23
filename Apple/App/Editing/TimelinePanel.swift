import SwiftUI

struct TimelinePanel: View {
    let session: WorkbenchSession
    let tabState: TimelineTabState?

    @Environment(\.horizontalSizeClass) private var sizeClass
    @SceneStorage("timeline.audioSnap") private var previousAudioSnap = false
    @SceneStorage("timeline.follow") private var previousFollow = true
    @SceneStorage("timeline.follow.migrated") private var didMigrateFollow = false
    @State private var trackProjection: (revision: UInt64, tracks: [TimelineViewportContent.Track])?
    private var collapsed: Set<String> { Set(session.workspaceState.timeline.collapsedTrackIds) }
    private var follow: Bool { session.workspaceState.followPlayback }
    @State private var classicStart: MediaTimestamp?
    @State private var showPostProcessor = false
    @State private var zoom = TimelineViewport.ZoomRequest()
    @State private var scale = 45.0
    @State private var trackDialogs = TrackManagementDialogs()
    private let design = WorkbenchDesign.shared

    private var compact: Bool { sizeClass == .compact }
    private var projection: (revision: UInt64, tracks: [TimelineViewportContent.Track]) {
        let revision = session.previewRevision
        if let trackProjection, trackProjection.revision == revision { return trackProjection }
        return (revision, projectTracks())
    }
    private var settings: MobileSettings { .shared }
    private var audioSnap: Bool { preference("TimelineAudioSnapEnabled", default: previousAudioSnap) }
    private var snap: Bool { preference("TimelineSnapEnabled", default: true) }
    private var step: Bool { preference("TimelineStepEnabled", default: false) }
    private var wave: Bool { preference("TimelineWaveformVisible", default: true) }
    private var spectrum: Bool { preference("TimelineSpectrumVisible", default: false) }
    private var autoSeek: Bool { preference("TimelineAutoSeekEnabled", default: true) }
    private var classic: Bool { preference("TimelineClassicTimingEnabled", default: false) }

    init(session: WorkbenchSession, tabState: TimelineTabState?) {
        self.session = session
        self.tabState = tabState
        _scale = State(initialValue: Double(tabState?.viewport?.scale ?? 45))
    }

    private func preference(_ key: String, default defaultValue: Bool) -> Bool {
        settings.value(key)?.boolean ?? defaultValue
    }

    var body: some View {
        let content = viewportContent
        VStack(spacing: 0) {
            PanelHeader(title: "时间线", icon: "timeline.selection") {
                WorkbenchToolbarButton("缩小时间线", icon: "minus") { zoom = .init(multiplier: 1 / 1.4) }
                Text("\(scale.formatted(.number.precision(.fractionLength(scale < 1 ? 2 : 0)))) px/s")
                    .font(.caption.monospacedDigit())
                    .foregroundStyle(.secondary)
                    .accessibilityLabel("时间线比例，每秒 \(scale.formatted()) 点")
                WorkbenchToolbarButton("放大时间线", icon: "plus") { zoom = .init(multiplier: 1.4) }
            }

            if compact {
                toolbar(content, axis: .horizontal)
            }
            HStack(spacing: 0) {
                if !compact {
                    toolbar(content, axis: .vertical)
                }
                TimelineViewport(configure: updateViewport)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .clipped()
            }
            if classic {
                Text(classicStart.map { "起点 \($0.display) · 点选终点" } ?? "点选起点")
                    .font(.caption2)
                    .foregroundStyle(WorkbenchTheme.accent)
                    .padding(.horizontal, 9)
                    .padding(.vertical, 6)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(WorkbenchTheme.inset)
            }
        }
        .accessibilityIdentifier("workbench.timeline")
        .parityBounds("parity.timeline")
        .onDisappear { session.clipTrackState.timelineHasKeyboardFocus = false }
        .onChange(of: session.workspacePresentation, initial: true) {
            if !didMigrateFollow, !previousFollow, session.migrateLegacyFollowPlayback(previousFollow) {
                didMigrateFollow = true
            }
        }
        .onAppear {
            if settings.value("TimelineAudioSnapEnabled") == nil, previousAudioSnap {
                settings.set("TimelineAudioSnapEnabled", .bool(true))
            }
        }
        .onChange(of: session.previewRevision, initial: true) {
            trackProjection = (session.previewRevision, projectTracks())
        }
        .sheet(isPresented: $showPostProcessor) {
            TimelinePostProcessorPanel(session: session)
        }
        .trackManagementDialogs(session: session, state: $trackDialogs)
    }

    private func updateViewport(_ view: TimelineViewportView) {
        let content = viewportContent
        view.onScale = { scale = Double($0) }
        view.onSeek = seek
        view.onStep = step(mediaFrames:)
        view.onViewportCommit = session.setWorkspaceViewport
        view.onPlaybackRange = session.setPlaybackRange
        view.onClearRangeAndSeek = session.clearPlaybackRangeAndSeek(to:)
        view.onSelect = select
        view.onSpeechSelection = { session.media.koumori.speech.selectOnTimeline($0, session: session) }
        view.onSelectTrack = select(trackID:)
        view.onCollapse = toggleCollapsed
        view.onEdit = commit
        view.onMoveMarker = moveMarker
        view.onAudioTrackHeightChanged = { settings.setAudioTrackHeight($0, to: $1) }
        view.shortcuts = ClipHardwareShortcuts()
        view.copyClips = content.selectedLayer != nil && !session.isSavingProject ? { copySelection() } : nil
        view.pasteClips = session.canPasteClips ? { _ = session.pasteClips() } : nil
        view.deleteClips = !content.selectedLayers.isEmpty && !session.isSavingProject ? {
            session.removeClips(session.selectedTimelineClipIDs)
        } : nil
        view.onKeyboardFocus = { session.clipTrackState.timelineHasKeyboardFocus = $0 }
        view.onTrackMenu = trackContextActions
        view.onEmptyClipMenu = emptyClipContextActions
        view.onClipMenu = { clipContextActions($0, selected: content.selectedLayers) }
        view.update(content, zoom: zoom, tabState: tabState)
    }

    private func projectTracks() -> [TimelineViewportContent.Track] {
        let subtitleTracks = session.snapshot?.tracks ?? []
        let cues = Dictionary(uniqueKeysWithValues: subtitleTracks.flatMap(\.cues).map { ($0.id, $0) })
        return session.snapshot?.sceneTracks?.map { track in
            TimelineViewportContent.Track(id: track.id, name: track.name, clips: track.clips.map { clip in
                let cue = clip.subtitleId.flatMap { cues[$0] }
                let title = cue.map { $0.text.isEmpty ? "空字幕" : $0.text } ?? clip.name
                return TimelineViewportContent.Clip(id: clip.id, trackID: track.id, startTime: clip.start,
                                                   endTime: clip.end, title: title, scene: clip)
            })
        } ?? subtitleTracks.map { track in
            TimelineViewportContent.Track(id: track.id, name: track.name, clips: track.cues.map { cue in
                TimelineViewportContent.Clip(id: cue.layerId, trackID: track.id, startTime: cue.start,
                                             endTime: cue.end, title: cue.text.isEmpty ? "空字幕" : cue.text, scene: nil)
            })
        }
    }

    private var viewportContent: TimelineViewportContent {
        let (revision, tracks) = projection
        let speech = session.media.koumori.speech
        let layerEnd = tracks.lazy.flatMap(\.clips).map(\.end).max() ?? 0
        let palette = TimelineViewportContent.Palette(wave: settings.waveformColor, start: settings.clipStartColor,
                                                     end: settings.clipEndColor, selected: settings.selectedClipColor,
                                                     inactive: settings.inactiveClipColor, low: settings.spectrumLowColor,
                                                     middle: settings.spectrumMidColor, high: settings.spectrumHighColor)
        return TimelineViewportContent(revision: revision, tracks: tracks, collapsed: collapsed, selectedLayer: session.selectedSceneLayerID,
                                      selectedTrack: session.trackID, selectedLayers: session.selectedTimelineClipIDs,
                                      disabledTracks: session.disabledPreviewTrackIDs, playhead: session.projectTime,
                                      seekGeneration: session.clipTrackState.timelineSeekGeneration,
                                      duration: max(session.timelineDuration, layerEnd),
                                      audioOffset: session.playbackOffset, audio: session.media.audioAnalysis, palette: palette,
                                      wave: wave, spectrum: spectrum, audioTrackHeights: settings.audioTrackHeights,
                                      audioTrackLocale: settings.locale, waveformGain: settings.waveformGain,
                                      spectrumBrightness: settings.spectrumBrightness, spectrumContrast: settings.spectrumContrast,
                                      snap: snap, audioSnap: audioSnap,
                                      modelBoundaries: settings.koumoriSnapEnabled ? session.media.koumori.boundaries : nil,
                                      speech: speech.showTimeline && speech.speakers.isCurrent(session) ? speech.speakers.timeline : nil,
                                      speechFocus: speech.speakers.focus,
                                      maximumModelSnap: Double(settings.koumoriSnapMilliseconds) / 1000,
                                      follow: follow, step: step,
                                      isPlaying: session.media.isPlaying, classic: classic, classicStart: classicStart?.seconds,
                                      playbackRange: session.playbackRange, showsDragOffset: settings.showsTimelineDragOffset,
                                      workspacePresentation: session.workspacePresentation,
                                      workspaceViewport: session.workspaceState.viewport?.value)
    }

    private func toolbar(_ content: TimelineViewportContent, axis: Axis) -> some View {
        let spacing = design.metric("toolbarButtonSpacing")
        let layout = axis == .vertical ? AnyLayout(VStackLayout(spacing: spacing)) : AnyLayout(HStackLayout(spacing: spacing))
        return ScrollView(axis == .vertical ? .vertical : .horizontal) {
            layout {
                WorkbenchToolbarButton("删除片段", icon: "trash") {
                    session.removeClips(session.selectedTimelineClipIDs)
                }
                .disabled(content.selectedLayers.isEmpty || session.isSavingProject)
                .accessibilityIdentifier("timeline.delete")
                WorkbenchToolbarButton("片段边界吸附", icon: "point.topleft.down.to.point.bottomright.curvepath", selected: snap) {
                    settings.set("TimelineSnapEnabled", .bool(!snap))
                }
                WorkbenchToolbarButton("按最小刻度步进", icon: "ruler", selected: step) {
                    settings.set("TimelineStepEnabled", .bool(!step))
                }
                WorkbenchToolbarButton("音频能量边界吸附", icon: "waveform.path", selected: audioSnap) {
                    settings.set("TimelineAudioSnapEnabled", .bool(!audioSnap))
                }
                    .disabled(content.audio == nil)
                WorkbenchToolbarButton("Koumori 智能吸附", icon: "wand.and.stars", selected: settings.koumoriSnapEnabled) {
                    settings.koumoriSnapEnabled.toggle()
                    if settings.koumoriSnapEnabled { session.media.analyzeTiming() }
                }
                .disabled(!session.media.hasAudio)
                WorkbenchToolbarButton("显示语谱能量图", icon: "chart.bar.xaxis", selected: spectrum) {
                    settings.set("TimelineSpectrumVisible", .bool(!spectrum))
                }
                .accessibilityIdentifier("timeline.spectrogram.toggle")
                WorkbenchToolbarButton("显示波形", icon: "waveform", selected: wave) {
                    settings.set("TimelineWaveformVisible", .bool(!wave))
                }
                .accessibilityIdentifier("timeline.waveform.toggle")
                WorkbenchToolbarButton("选中片段时自动定位", icon: "scope", selected: autoSeek) {
                    settings.set("TimelineAutoSeekEnabled", .bool(!autoSeek))
                }
                WorkbenchToolbarButton("时间线跟随播放", icon: "location.viewfinder", selected: follow) { session.setFollowPlayback(!follow) }
                WorkbenchToolbarButton("展开所有轨道动画", icon: "chevron.down.2") { setCollapsed([]) }
                    .disabled(collapsed.isEmpty)
                WorkbenchToolbarButton("折叠所有轨道动画", icon: "chevron.up.2") { setCollapsed(Set(content.tracks.map(\.id))) }
                    .disabled(!content.tracks.contains {
                        !collapsed.contains($0.id) && $0.clips.contains { !$0.markers.isEmpty }
                    })
                WorkbenchToolbarButton("经典打轴", icon: "cursorarrow.click.2", selected: classic) {
                    settings.set("TimelineClassicTimingEnabled", .bool(!classic))
                    classicStart = nil
                }
                WorkbenchToolbarButton("事件后续处理器", icon: "clock.arrow.circlepath") { showPostProcessor = true }
                    .disabled(!content.tracks.contains { !$0.clips.isEmpty })
            }
            .padding(axis == .vertical ? .vertical : .horizontal, 3)
        }
        .scrollIndicators(.hidden)
        .frame(width: axis == .vertical ? 38 : nil, height: axis == .horizontal ? 38 : nil)
        .background(WorkbenchTheme.inset)
        .accessibilityLabel("时间线工具栏")
    }

    private func toggleCollapsed(_ id: String) {
        var next = collapsed
        if next.remove(id) == nil { next.insert(id) }
        setCollapsed(next)
    }

    private func setCollapsed(_ tracks: Set<String>) {
        session.setWorkspaceCollapsedTracks(tracks)
    }

    private func select(trackID: String) {
        session.clipTrackState.clearClipSelection()
        session.sceneLayerID = nil
        if let track = session.snapshot?.tracks.first(where: { $0.id == trackID }) {
            session.select(track: track)
        } else {
            session.trackID = trackID
            session.cueID = nil
        }
    }

    private func select(_ clip: TimelineViewportContent.Clip) {
        session.clipTrackState.clearClipSelection()
        selectPrimary(clip)
        if autoSeek { session.seek(clip.start) }
    }

    private func selectPrimary(_ clip: TimelineViewportContent.Clip) {
        if let scene = clip.scene {
            session.selectSceneClip(scene, seekToStart: false)
        } else if let track = session.snapshot?.tracks.first(where: { $0.id == clip.trackID }),
                  let cue = track.cues.first(where: { $0.layerId == clip.id }) {
            session.sceneLayerID = nil
            session.trackID = track.id
            session.cueID = cue.id
        }
    }

    private func copySelection() {
        guard let primary = session.selectedSceneLayerID else { return }
        session.copyClips(session.selectedTimelineClipIDs, primary: primary, referenceTrackID: session.trackID)
    }

    private func trackContextActions(_ id: String) -> [TimelineMenuAction] {
        guard let target = session.trackManagementTarget(id) else { return [] }
        let actions = TrackManagementAction.allCases.map { action in
            TimelineMenuAction(title: String(localized: action.label(target)), symbol: action.icon(target),
                               enabled: !session.isSavingProject && action.enabled(target), destructive: action == .delete) {
                trackDialogs.perform(action, target: target, session: session)
            }
        }
        return actions + [pasteAction(on: id)]
    }

    private func clipContextActions(_ clip: TimelineViewportContent.Clip, selected: Set<String>) -> [TimelineMenuAction] {
        let included = selected.contains(clip.id)
        let deletionTargets: Set<String> = included ? selected : [clip.id]
        let projectID = session.snapshot?.id
        return [
            TimelineMenuAction(title: String(localized: "复制片段"), symbol: "doc.on.doc", enabled: !session.isSavingProject) {
                let group = included ? session.selectedTimelineClipIDs : [clip.id]
                let primary = included ? session.selectedSceneLayerID ?? clip.id : clip.id
                let reference = included ? session.trackID : clip.trackID
                session.copyClips(group, primary: primary, referenceTrackID: reference)
            },
            pasteAction(on: clip.trackID),
            TimelineMenuAction(title: included ? String(localized: "从片段选择中移除") : String(localized: "加入片段选择"),
                               symbol: included ? "minus.circle" : "plus.circle",
                               enabled: !included || selected.count > 1) {
                toggleClipSelection(clip)
            },
            TimelineMenuAction(title: String(localized: "删除片段", locale: settings.locale), symbol: "trash",
                               enabled: !session.isSavingProject, destructive: true) {
                guard session.snapshot?.id == projectID else { return }
                session.removeClips(deletionTargets)
            }
        ]
    }

    private func emptyClipContextActions(_ trackID: String, _ start: MediaTimestamp) -> [TimelineMenuAction] {
        guard let track = session.trackManagementTarget(trackID) else { return [] }
        let create = TimelineMenuAction(title: String(localized: "创建字幕片段"), symbol: "plus",
                                        enabled: !session.isSavingProject) {
            guard session.snapshot?.id == track.projectID,
                  session.trackManagementTarget(trackID) != nil,
                  session.addCue(start: start, trackID: trackID) else { return }
            if autoSeek { session.seek(start.seconds) }
        }
        return [create] + trackContextActions(trackID)
    }

    private func pasteAction(on track: String) -> TimelineMenuAction {
        TimelineMenuAction(title: String(localized: "在播放头粘贴片段"), symbol: "document.on.clipboard",
                           enabled: session.canPasteClips) {
            session.pasteClips(in: track)
        }
    }

    private func toggleClipSelection(_ clip: TimelineViewportContent.Clip) {
        var selected = session.selectedTimelineClipIDs
        if selected.remove(clip.id) != nil {
            if clip.id == session.selectedSceneLayerID,
               let next = projection.tracks.lazy.flatMap(\.clips).first(where: { selected.contains($0.id) }) {
                selectPrimary(next)
            }
        } else {
            selected.insert(clip.id)
            selectPrimary(clip)
        }
        session.rememberClipSelection(selected, primary: session.selectedSceneLayerID)
    }

    private func seek(_ time: MediaTimestamp) {
        session.seek(time.seconds)
        guard classic else { return }
        guard let start = classicStart else {
            classicStart = time
            return
        }
        guard abs(time.seconds - start.seconds) >= 0.001 else { return }
        let (begin, end) = start.seconds <= time.seconds ? (start, time) : (time, start)
        if let cue = session.cue {
            guard updateTiming(layer: cue.layerId, track: session.track?.id ?? "", start: begin, end: end, move: false) else {
                return
            }
        } else {
            guard session.addCue(start: begin, end: end) else { return }
        }
        classicStart = nil
    }

    private func step(mediaFrames count: Int) {
        session.stepPlayback(by: count)
    }

    private func moveMarker(_ marker: SceneTimelineMarker, layer: String, time: MediaTimestamp) {
        session.moveSceneKeyframe(marker, clipID: layer, to: time)
    }

    private func commit(_ draft: TimelineViewportContent.Drag) {
        guard updateTiming(layer: draft.clip.id, track: draft.trackID, start: draft.startTime, end: draft.endTime,
                           move: draft.edge == .move) else { return }
        if let updated = session.sceneClip(id: draft.clip.id) {
            session.selectSceneClip(updated, seekToStart: false)
        } else if let track = session.snapshot?.tracks.first(where: { $0.id == draft.trackID }),
                  let cue = track.cues.first(where: { $0.layerId == draft.clip.id }) {
            session.trackID = track.id
            session.cueID = cue.id
        }
    }

    private func updateTiming(layer: String, track: String, start: MediaTimestamp?, end: MediaTimestamp?, move: Bool) -> Bool {
        var command = EngineCommand(kind: "updateLayerTiming")
        command.id = layer
        command.trackId = track
        command.start = start
        command.end = end
        command.isEnabled = move
        return session.perform(command)
    }
}
