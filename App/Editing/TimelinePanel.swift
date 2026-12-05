import SwiftUI

struct TimelinePanel: View {
    let session: WorkbenchSession

    @Environment(\.horizontalSizeClass) private var sizeClass
    @SceneStorage("timeline.audioSnap") private var audioSnap = false
    @SceneStorage("timeline.follow") private var follow = true
    @State private var tracks: [TimelineViewportContent.Track] = []
    @State private var collapsed: Set<String> = []
    @State private var classicStart: Double?
    @State private var showPostProcessor = false
    @State private var zoom = TimelineViewport.ZoomRequest()
    @State private var scale = 45.0
    @State private var trackDialogs = TrackManagementDialogs()

    private var compact: Bool { sizeClass == .compact }
    private var settings: MobileSettings { .shared }
    private var snap: Bool { preference("TimelineSnapEnabled", default: true) }
    private var step: Bool { preference("TimelineStepEnabled", default: false) }
    private var wave: Bool { preference("TimelineWaveformVisible", default: true) }
    private var spectrum: Bool { preference("TimelineSpectrumVisible", default: false) }
    private var autoSeek: Bool { preference("TimelineAutoSeekEnabled", default: true) }
    private var classic: Bool { preference("TimelineClassicTimingEnabled", default: false) }

    private func preference(_ key: String, default defaultValue: Bool) -> Bool {
        settings.value(key)?.boolean ?? defaultValue
    }

    var body: some View {
        let content = viewportContent
        VStack(spacing: 0) {
            PanelHeader(title: "时间线", icon: "timeline.selection") {
                Button("缩小时间线", systemImage: "minus") { zoom = .init(multiplier: 1 / 1.4) }
                    .labelStyle(.iconOnly)
                Text("\(scale.formatted(.number.precision(.fractionLength(scale < 1 ? 2 : 0)))) px/s")
                    .font(.caption.monospacedDigit())
                    .foregroundStyle(.secondary)
                    .accessibilityLabel("时间线比例，每秒 \(scale.formatted()) 点")
                Button("放大时间线", systemImage: "plus") { zoom = .init(multiplier: 1.4) }
                    .labelStyle(.iconOnly)
            }
            .buttonStyle(.borderless)

            if compact {
                toolbar(content, axis: .horizontal)
            }
            HStack(spacing: 0) {
                if !compact {
                    toolbar(content, axis: .vertical)
                }
                timelineViewport(content)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .clipped()
            }
            if classic {
                Text(classicStart.map { "起点 \(MediaTimestamp(seconds: $0).display) · 点选终点" } ?? "点选起点")
                    .font(.caption2)
                    .foregroundStyle(WorkbenchTheme.accent)
                    .padding(.horizontal, 9)
                    .padding(.vertical, 6)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(WorkbenchTheme.inset)
            }
        }
        .accessibilityIdentifier("workbench.timeline")
        .onChange(of: session.previewRevision, initial: true) {
            tracks = projectTracks()
        }
        .sheet(isPresented: $showPostProcessor) {
            TimelinePostProcessorPanel(session: session)
        }
        .trackManagementDialogs(session: session, state: $trackDialogs)
    }

    private func timelineViewport(_ content: TimelineViewportContent) -> TimelineViewport {
        let copy: (() -> Void)? = content.selectedLayer != nil && !session.isSavingProject ? { copySelection() } : nil
        let paste: (() -> Void)? = session.canPasteClips ? { _ = session.pasteClips() } : nil
        return TimelineViewport(content: content, zoom: zoom, onScale: { scale = Double($0) },
                                onSeek: seek, onStep: step(mediaFrames:), onSelect: select,
                                onSelectTrack: select(trackID:), onCollapse: toggleCollapsed,
                                onEdit: commit, onMoveMarker: moveMarker,
                                shortcuts: ClipHardwareShortcuts(), onCopy: copy, onPaste: paste,
                                onTrackMenu: trackContextActions,
                                onClipMenu: { clipContextActions($0, selected: content.selectedLayers) })
    }

    private func projectTracks() -> [TimelineViewportContent.Track] {
        let subtitleTracks = session.snapshot?.tracks ?? []
        let cues = Dictionary(uniqueKeysWithValues: subtitleTracks.flatMap(\.cues).map { ($0.id, $0) })
        return session.snapshot?.sceneTracks?.map { track in
            TimelineViewportContent.Track(id: track.id, name: track.name, clips: track.clips.map { clip in
                let cue = clip.subtitleId.flatMap { cues[$0] }
                let title = cue.map { $0.text.isEmpty ? "空字幕" : $0.text } ?? clip.name
                return TimelineViewportContent.Clip(id: clip.id, trackID: track.id, start: clip.start.seconds,
                                                   end: clip.end.seconds, title: title, scene: clip)
            })
        } ?? subtitleTracks.map { track in
            TimelineViewportContent.Track(id: track.id, name: track.name, clips: track.cues.map { cue in
                TimelineViewportContent.Clip(id: cue.layerId, trackID: track.id, start: cue.start.seconds,
                                             end: cue.end.seconds, title: cue.text.isEmpty ? "空字幕" : cue.text, scene: nil)
            })
        }
    }

    private var viewportContent: TimelineViewportContent {
        let layerEnd = tracks.lazy.flatMap(\.clips).map(\.end).max() ?? 0
        let palette = TimelineViewportContent.Palette(wave: settings.waveformColor, start: settings.clipStartColor,
                                                     end: settings.clipEndColor, selected: settings.selectedClipColor,
                                                     inactive: settings.inactiveClipColor, low: settings.spectrumLowColor,
                                                     middle: settings.spectrumMidColor, high: settings.spectrumHighColor)
        return TimelineViewportContent(revision: session.previewRevision, tracks: tracks, collapsed: collapsed, selectedLayer: session.selectedSceneLayerID,
                                      selectedTrack: session.trackID, selectedLayers: session.selectedTimelineClipIDs,
                                      disabledTracks: session.disabledPreviewTrackIDs, playhead: session.projectTime,
                                      duration: max(session.timelineDuration, layerEnd),
                                      audioOffset: session.playbackOffset, audio: session.media.audioAnalysis, palette: palette,
                                      wave: wave, spectrum: spectrum, waveformGain: settings.waveformGain,
                                      spectrumBrightness: settings.spectrumBrightness, spectrumContrast: settings.spectrumContrast,
                                      snap: snap, audioSnap: audioSnap,
                                      modelBoundaries: settings.koumoriSnapEnabled ? session.media.koumori.boundaries : nil,
                                      maximumModelSnap: Double(settings.koumoriSnapMilliseconds) / 1000,
                                      follow: follow, step: step,
                                      isPlaying: session.media.isPlaying, classic: classic, classicStart: classicStart)
    }

    private func toolbar(_ content: TimelineViewportContent, axis: Axis) -> some View {
        let layout = axis == .vertical ? AnyLayout(VStackLayout(spacing: 1)) : AnyLayout(HStackLayout(spacing: 1))
        return ScrollView(axis == .vertical ? .vertical : .horizontal) {
            layout {
                toggle("片段边界吸附", icon: "point.topleft.down.to.point.bottomright.curvepath", active: snap) { settings.set("TimelineSnapEnabled", .bool(!snap)) }
                toggle("按最小刻度步进", icon: "ruler", active: step) { settings.set("TimelineStepEnabled", .bool(!step)) }
                toggle("音频能量边界吸附", icon: "waveform.path", active: audioSnap) { audioSnap.toggle() }
                    .disabled(content.audio == nil)
                toggle("Koumori 智能吸附", icon: "wand.and.stars", active: settings.koumoriSnapEnabled) {
                    settings.koumoriSnapEnabled.toggle()
                    if settings.koumoriSnapEnabled { session.media.analyzeTiming() }
                }
                .disabled(!session.media.hasAudio)
                toggle("显示语谱能量图", icon: "chart.bar.xaxis", active: spectrum) { settings.set("TimelineSpectrumVisible", .bool(!spectrum)) }
                toggle("显示波形", icon: "waveform", active: wave) { settings.set("TimelineWaveformVisible", .bool(!wave)) }
                toggle("选中片段时自动定位", icon: "scope", active: autoSeek) { settings.set("TimelineAutoSeekEnabled", .bool(!autoSeek)) }
                toggle("时间线跟随播放", icon: "location.viewfinder", active: follow) { follow.toggle() }
                button("展开所有轨道动画", icon: "chevron.down.2") { collapsed.removeAll() }
                    .disabled(collapsed.isEmpty)
                button("折叠所有轨道动画", icon: "chevron.up.2") {
                    collapsed = Set(content.tracks.map(\.id))
                }
                .disabled(content.tracks.allSatisfy { $0.clips.allSatisfy { $0.markers.isEmpty } || collapsed.contains($0.id) })
                toggle("经典打轴", icon: "cursorarrow.click.2", active: classic) {
                    settings.set("TimelineClassicTimingEnabled", .bool(!classic))
                    classicStart = nil
                }
                button("事件后续处理器", icon: "clock.arrow.circlepath") { showPostProcessor = true }
                    .disabled(content.tracks.allSatisfy { $0.clips.isEmpty })
            }
            .padding(axis == .vertical ? .vertical : .horizontal, 3)
        }
        .scrollIndicators(.hidden)
        .frame(width: axis == .vertical ? 38 : nil, height: axis == .horizontal ? 38 : nil)
        .background(WorkbenchTheme.inset)
        .accessibilityLabel("时间线工具栏")
    }

    private func button(_ label: String, icon: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: icon)
                .font(.system(size: 15, weight: .medium))
                .frame(width: 35, height: 35)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .hoverEffect(.highlight)
        .accessibilityLabel(label)
        .help(label)
    }

    private func toggle(_ label: String, icon: String, active: Bool, action: @escaping () -> Void) -> some View {
        button(label, icon: icon, action: action)
            .foregroundStyle(active ? WorkbenchTheme.accent : .secondary)
            .background(active ? WorkbenchTheme.accent.opacity(0.10) : .clear, in: .rect(cornerRadius: 6))
            .accessibilityAddTraits(active ? .isSelected : [])
    }

    private func toggleCollapsed(_ id: String) {
        if collapsed.contains(id) {
            collapsed.remove(id)
        } else {
            collapsed.insert(id)
        }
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
            }
        ]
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
               let next = tracks.lazy.flatMap(\.clips).first(where: { selected.contains($0.id) }) {
                selectPrimary(next)
            }
        } else {
            selected.insert(clip.id)
            selectPrimary(clip)
        }
        session.rememberClipSelection(selected, primary: session.selectedSceneLayerID)
    }

    private func seek(_ time: Double) {
        session.seek(time)
        guard classic else { return }
        guard let start = classicStart else {
            classicStart = time
            return
        }
        guard abs(time - start) >= 0.001 else { return }
        let begin = min(start, time)
        let end = max(start, time)
        if let cue = session.cue {
            guard updateTiming(layer: cue.layerId, track: session.track?.id ?? "", start: begin, end: end, move: false) else {
                return
            }
        } else {
            session.addCue(start: begin, end: end)
        }
        classicStart = nil
    }

    private func step(mediaFrames count: Int) {
        if session.media.sourceURL == nil {
            session.seek(max(0, session.projectTime + Double(count) / session.media.frameRate))
        } else {
            session.media.step(by: count)
        }
    }

    private func moveMarker(_ marker: SceneTimelineMarker, layer: String, time: Double) {
        session.moveSceneKeyframe(marker, clipID: layer, to: MediaTimestamp(seconds: time))
    }

    private func commit(_ draft: TimelineViewportContent.Drag) {
        guard updateTiming(layer: draft.clip.id, track: draft.trackID, start: draft.start, end: draft.end,
                           move: draft.edge == .move) else { return }
        if let updated = session.sceneClip(id: draft.clip.id) {
            session.selectSceneClip(updated, seekToStart: false)
        } else if let track = session.snapshot?.tracks.first(where: { $0.id == draft.trackID }),
                  let cue = track.cues.first(where: { $0.layerId == draft.clip.id }) {
            session.trackID = track.id
            session.cueID = cue.id
        }
    }

    private func updateTiming(layer: String, track: String, start: Double, end: Double, move: Bool) -> Bool {
        var command = EngineCommand(kind: "updateLayerTiming")
        command.id = layer
        command.trackId = track
        command.start = MediaTimestamp(seconds: start)
        command.end = MediaTimestamp(seconds: end)
        command.isEnabled = move
        return session.perform(command)
    }
}
