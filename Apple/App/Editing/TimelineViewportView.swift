import SwiftUI
import UIKit
import UIKit.UIGestureRecognizerSubclass

private struct TimelineClipPointerState: Hashable {
    let edge: TimelineViewportContent.Drag.Edge
    let dragging: Bool
}

private final class TimelineTouchPan: UIPanGestureRecognizer {
    private(set) var initialLocation: CGPoint?
    private(set) var usesPointer = false
    private(set) var usesFinger = false

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent) {
        if initialLocation == nil, let view, let touch = touches.first {
            initialLocation = touch.location(in: view)
            usesPointer = touch.type == .indirectPointer
            usesFinger = touch.type == .direct
        }
        super.touchesBegan(touches, with: event)
    }

    override func reset() {
        super.reset()
        initialLocation = nil
        usesPointer = false
        usesFinger = false
    }
}

@MainActor
final class TimelineViewportView: ClipShortcutResponderView, UIKeyInput, UIGestureRecognizerDelegate, UIContextMenuInteractionDelegate, UIPointerInteractionDelegate {
    // iPadOS routes unmodified deletion through UIKeyInput. The timeline has no onscreen keyboard.
    private let timelineInputView = TimelineKeyboardInputView()
    var autocorrectionType: UITextAutocorrectionType = .no
    override var inputView: UIView? { timelineInputView }
    override var acceptsClipShortcuts: Bool { super.acceptsClipShortcuts && !hasActiveEditGesture }
    var hasText: Bool { deleteClips != nil }
    func insertText(_ text: String) {
        guard text.count == 1 else { return }
        let input = text == "\n" ? "\r" : text.lowercased()
        handleShortcut(MobileShortcutKey(input: input, modifiers: text.lowercased() == text ? [] : .shift))
    }

    func deleteBackward() {
        handleShortcut(MobileShortcutKey(input: UIKeyCommand.inputDelete, modifiers: []))
    }

    var onKeyboardFocus: ((Bool) -> Void)?

    @discardableResult override func becomeFirstResponder() -> Bool {
        let focused = super.becomeFirstResponder()
        if focused { onKeyboardFocus?(true) }
        return focused
    }

    @discardableResult override func resignFirstResponder() -> Bool {
        let resigned = super.resignFirstResponder()
        if resigned { onKeyboardFocus?(false) }
        return resigned
    }

    var onScale: ((CGFloat) -> Void)?
    var onSeek: ((MediaTimestamp) -> Void)?
    var onStep: ((Int) -> Void)?
    var onPlaybackRange: ((TimelineRange) -> Void)?
    var onClearRangeAndSeek: ((Double) -> Void)?
    var onViewportCommit: ((TimelineViewportState) -> Void)?
    var onSelect: ((TimelineViewportContent.Clip) -> Void)?
    var onSpeechSelection: ((SpeechTimelineItem) -> Void)?
    var onSelectTrack: ((String) -> Void)?
    var onCollapse: ((String) -> Void)?
    var onEdit: ((TimelineViewportContent.Drag) -> Void)?
    var onMoveMarker: ((SceneTimelineMarker, String, MediaTimestamp) -> Void)?
    var onAudioTrackHeightChanged: ((TimelineAudioTrack, Int) -> Void)?
    var onTrackMenu: ((String) -> [TimelineMenuAction])?
    var onEmptyClipMenu: ((String, MediaTimestamp) -> [TimelineMenuAction])?
    var onClipMenu: ((TimelineViewportContent.Clip) -> [TimelineMenuAction])?

    private var content: TimelineViewportContent?
    private var viewport = TimelineViewportState()
    private var tabState: TimelineTabState?
    private var previousZoom: TimelineViewport.ZoomRequest?
    private lazy var clipPointer = UIPointerInteraction(delegate: self)
    private let pointerMarks = TimelinePointerMarks()
    private var pointerLocation: CGPoint?
    private var rangeDragAnchor: Double?
    private var rangePlayheadAnchor: Double?
    private var rangeDraft: TimelineRange?
    private var dragOffsetAnchor: (point: CGPoint, leading: Bool)?
    private var clipDrag: TimelineViewportContent.Drag? {
        didSet {
            if clipDrag == nil { dragOffsetAnchor = nil }
            if oldValue?.edge != clipDrag?.edge { clipPointer.invalidate() }
        }
    }
    private var markerDrag: MarkerDrag?
    private var lastPan = CGPoint.zero
    private var pinchTime: Double?
    private var pinchScale: CGFloat = 1
    private var snapPoints: [MediaTimestamp] = []
    private var dragSnapPoints: [MediaTimestamp] = []
    private var spectrumKey: SpectrumImageKey?
    private var spectrumImage: CGImage?
    private var userNavigatedUntil = Date.distantPast
    private var accessibilityGeometryDirty = true
    private var detail: TimelineAudioDetail?
    private var detailTask: Task<Void, Never>?
    private var detailKey: AudioDetailKey?
    private var audioTrackResize: AudioTrackResize?
    private var touchOwnsAudioResize = false
    private var scrollOwnsAudioResize = false
    private var scrollAudioCandidate: TimelineAudioTrack?

    private let rulerHeight: CGFloat = 27
    private let clipHeight: CGFloat = 34
    private let markerHeight: CGFloat = 21
    private let audioResizeGripHeight: CGFloat = 20

    private var labelWidth: CGFloat { min(112, max(60, bounds.width * 0.16)) }
    private var timeWidth: CGFloat { max(1, bounds.width - labelWidth) }
    private var duration: Double { content?.duration ?? 10 }

    private var waveHeight: CGFloat { audioTrackHeight(.waveform) }
    private var spectrumHeight: CGFloat { audioTrackHeight(.spectrogram) }
    private var speechHeight: CGFloat { CGFloat(content?.speech?.laneCount ?? 0) * clipHeight }
    private var audioHeight: CGFloat { waveHeight + spectrumHeight + speechHeight }

    private var contentRowsHeight: CGFloat {
        audioHeight + (content?.tracks.reduce(0) { $0 + rowHeight($1) } ?? 0)
    }

    private var playheadColor: UIColor { UIColor(WorkbenchTheme.warning) }
    var hasActiveEditGesture: Bool {
        clipDrag != nil || markerDrag != nil || pinchTime != nil || audioTrackResize != nil || rangeDragAnchor != nil
    }

    init() {
        super.init(frame: .zero)
        backgroundColor = UIColor(WorkbenchTheme.canvas)
        contentMode = .redraw
        isMultipleTouchEnabled = true
        accessibilityIdentifier = "workbench.timeline.viewport"
        inputAssistantItem.leadingBarButtonGroups = []
        inputAssistantItem.trailingBarButtonGroups = []

        let drag = TimelineTouchPan(target: self, action: #selector(pan(_:)))
        drag.delegate = self
        addGestureRecognizer(drag)
        let pinch = UIPinchGestureRecognizer(target: self, action: #selector(magnify(_:)))
        pinch.delegate = self
        addGestureRecognizer(pinch)
        let pointerRange = TimelineRangePointerGesture(target: self, action: #selector(selectPointerRange(_:)))
        pointerRange.allowedTouchTypes = [NSNumber(value: UITouch.TouchType.indirectPointer.rawValue)]
        pointerRange.acceptsLocation = { [weak self] in self?.isRulerPoint($0) == true }
        addGestureRecognizer(pointerRange)
        drag.require(toFail: pointerRange)

        let touchRange = UILongPressGestureRecognizer(target: self, action: #selector(selectTouchRange(_:)))
        touchRange.allowedTouchTypes = [NSNumber(value: UITouch.TouchType.direct.rawValue)]
        touchRange.delegate = self
        addGestureRecognizer(touchRange)

        let tap = UITapGestureRecognizer(target: self, action: #selector(tapped(_:)))
        tap.require(toFail: drag)
        tap.require(toFail: touchRange)
        tap.require(toFail: pointerRange)
        addGestureRecognizer(tap)
        let scroll = UIPanGestureRecognizer(target: self, action: #selector(scrollPointer(_:)))
        scroll.allowedScrollTypesMask = .all
        scroll.allowedTouchTypes = []
        scroll.delegate = self
        addGestureRecognizer(scroll)
        let hover = UIHoverGestureRecognizer(target: self, action: #selector(hoverPointer(_:)))
        hover.allowedTouchTypes = [NSNumber(value: UITouch.TouchType.indirectPointer.rawValue)]
        addGestureRecognizer(hover)
        addSubview(pointerMarks)
        addInteraction(UIContextMenuInteraction(delegate: self))
        addInteraction(clipPointer)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is unavailable") }

    override func layoutSubviews() {
        super.layoutSubviews()
        updateViewport()
    }

    override func didMoveToWindow() {
        super.didMoveToWindow()
        if window == nil {
            finishAudioTrackResize(commit: false)
            touchOwnsAudioResize = false
            scrollOwnsAudioResize = false
            scrollAudioCandidate = nil
            pointerLocation = nil
            pointerMarks.isHidden = true
            detailTask?.cancel()
            detailKey = nil
            clipDrag = nil
            markerDrag = nil
            cancelRangeDraft()
        } else {
            refreshAudioDetail()
        }
    }

    func update(_ next: TimelineViewportContent, zoom: TimelineViewport.ZoomRequest, tabState: TimelineTabState?) {
        let sameTab = self.tabState === tabState
        if !sameTab || scrollAudioCandidate.map({ !next.isAudioTrackVisible($0) }) == true {
            scrollAudioCandidate = nil
        }
        if let resize = audioTrackResize,
           !sameTab || !next.isAudioTrackVisible(resize.track) || next.audioTrackHeights[resize.track] != resize.originalHeight {
            if sameTab { viewport.vertical = resize.originalVerticalOffset }
            audioTrackResize = nil
        }
        var restored = restoreViewport(from: tabState)
        let prior = content
        if prior?.workspacePresentation != next.workspacePresentation {
            cancelRangeDraft()
            clipDrag = nil
            markerDrag = nil
            viewport = next.workspaceViewport ?? TimelineViewportState()
            tabState?.viewport = viewport
            previousZoom = nil
            reportScale()
            restored = true
        }
        if prior?.revision != next.revision || prior?.tracks.count != next.tracks.count {
            snapPoints = regularSnapPoints(next, excluding: nil)
            if let draggedClip = clipDrag?.clip ?? markerDrag?.clip {
                dragSnapPoints = regularSnapPoints(next, excluding: draggedClip.id)
            }
            if let draft = clipDrag {
                clipDrag?.trimBoundary = next.trimBoundary(for: draft.clip, edge: draft.edge)
            }
            accessibilityGeometryDirty = true
        }
        if prior?.speech !== next.speech || prior?.speechFocus != next.speechFocus ||
            prior?.collapsed != next.collapsed || prior?.wave != next.wave || prior?.spectrum != next.spectrum ||
            prior?.audioTrackHeights != next.audioTrackHeights || prior?.audioTrackLocale != next.audioTrackLocale ||
            prior?.selectedLayer != next.selectedLayer || prior?.selectedTrack != next.selectedTrack ||
            prior?.selectedLayers != next.selectedLayers || prior?.disabledTracks != next.disabledTracks {
            accessibilityGeometryDirty = true
        }
        if prior?.audio?.id != next.audio?.id {
            detailTask?.cancel()
            detail = nil
            detailKey = nil
        }
        content = next
        var committedZoom = false
        if let previousZoom, previousZoom != zoom {
            let headX = viewport.x(for: next.playhead)
            let focus = (0...timeWidth).contains(headX) ? headX : timeWidth / 2
            viewport.zoom(to: viewport.scale * zoom.multiplier, anchoredAt: viewport.time(at: focus), x: focus)
            reportScale()
            accessibilityGeometryDirty = true
            committedZoom = true
        }
        previousZoom = zoom
        if !restored, prior?.seekGeneration != next.seekGeneration, next.seekGeneration != 0 {
            let x = viewport.x(for: next.playhead)
            if x < 0 || x >= timeWidth {
                viewport.horizontal = next.playhead * viewport.scale - timeWidth * 0.2
                accessibilityGeometryDirty = true
            }
        } else if !restored, next.follow, next.isPlaying, Date() >= userNavigatedUntil {
            let x = viewport.x(for: next.playhead)
            if x < 0 || x > timeWidth * 0.9 {
                viewport.horizontal = next.playhead * viewport.scale - timeWidth * 0.15
                accessibilityGeometryDirty = true
            }
        }
        clampViewport()
        if committedZoom {
            let updated = viewport
            let presentation = next.workspacePresentation
            DispatchQueue.main.async { [weak self] in
                guard let self, content?.workspacePresentation == presentation else { return }
                onViewportCommit?(updated)
            }
        }
        refreshAudioDetail()
        setNeedsDisplay()
    }

    func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer, shouldReceive touch: UITouch) -> Bool {
        guard gestureRecognizer is UILongPressGestureRecognizer else { return true }
        return isRulerPoint(touch.location(in: self))
    }

    private func isRulerPoint(_ point: CGPoint) -> Bool {
        bounds.contains(point) && point.x >= labelWidth && point.y < rulerHeight
    }

    @objc private func selectPointerRange(_ gesture: TimelineRangePointerGesture) {
        switch gesture.state {
        case .began:
            beginRange(at: gesture.initialLocation)
            rangePlayheadAnchor = min(duration, max(0, content?.playhead ?? 0))
            updateRangeDraft(at: gesture.pointerLocation, usePlayhead: true)
        case .changed:
            updateRangeDraft(at: gesture.pointerLocation, usePlayhead: !gesture.crossedDragThreshold)
        case .ended:
            updateRangeDraft(at: gesture.pointerLocation, usePlayhead: !gesture.crossedDragThreshold)
            commitRangeDraft()
        case .failed, .cancelled: cancelRangeDraft()
        default: break
        }
    }

    @objc private func selectTouchRange(_ gesture: UILongPressGestureRecognizer) {
        let point = gesture.location(in: self)
        switch gesture.state {
        case .began: beginRange(at: point)
        case .changed: updateRangeDraft(at: point)
        case .ended:
            updateRangeDraft(at: point)
            commitRangeDraft()
        case .failed, .cancelled: cancelRangeDraft()
        default: break
        }
    }

    private func beginRange(at point: CGPoint) {
        guard pinchTime == nil else { return }
        becomeFirstResponder()
        userNavigatedUntil = .now.addingTimeInterval(2)
        rangeDragAnchor = min(duration, max(0, timelineTime(at: point.x)))
    }

    private func updateRangeDraft(at point: CGPoint, usePlayhead: Bool = false) {
        guard let anchor = rangeDragAnchor, pinchTime == nil else { return }
        let end = min(duration, max(0, timelineTime(at: point.x)))
        rangeDraft = TimelineRange(usePlayhead ? rangePlayheadAnchor ?? anchor : anchor, end)
        setNeedsDisplay()
    }

    private func commitRangeDraft() {
        let completed = rangeDraft
        cancelRangeDraft()
        if let completed { onPlaybackRange?(completed) }
    }

    private func cancelRangeDraft() {
        rangeDragAnchor = nil
        rangePlayheadAnchor = nil
        rangeDraft = nil
        setNeedsDisplay()
    }

    func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer,
                           shouldRecognizeSimultaneouslyWith otherGestureRecognizer: UIGestureRecognizer) -> Bool {
        gestureRecognizer is UIPinchGestureRecognizer || otherGestureRecognizer is UIPinchGestureRecognizer
    }

    func contextMenuInteraction(_ interaction: UIContextMenuInteraction,
                                configurationForMenuAtLocation location: CGPoint) -> UIContextMenuConfiguration? {
        let actions: [TimelineMenuAction]
        if location.x >= labelWidth, let selected = clipHit(at: location)?.clip {
            actions = onClipMenu?(selected) ?? []
        } else if location.x >= labelWidth, let track = row(at: location.y, clipsOnly: true) {
            let start = MediaTimestamp(seconds: max(0, timelineTime(at: location.x)))
            actions = onEmptyClipMenu?(track.id, start) ?? []
        } else if let track = row(at: location.y) {
            actions = onTrackMenu?(track.id) ?? []
        } else {
            actions = []
        }
        guard !actions.isEmpty else { return nil }
        let menu = UIMenu(children: actions.map { $0.menuItem() })
        return UIContextMenuConfiguration(identifier: nil, previewProvider: nil) { _ in menu }
    }

    @objc private func magnify(_ gesture: UIPinchGestureRecognizer) {
        let x = min(timeWidth, max(0, gesture.location(in: self).x - labelWidth))
        switch gesture.state {
        case .began:
            finishAudioTrackResize(commit: false)
            userNavigatedUntil = .now.addingTimeInterval(2)
            clipDrag = nil
            markerDrag = nil
            cancelRangeDraft()
            pinchTime = viewport.time(at: x)
            pinchScale = viewport.scale
        case .changed:
            guard let pinchTime else { return }
            userNavigatedUntil = .now.addingTimeInterval(2)
            viewport.zoom(to: pinchScale * gesture.scale, anchoredAt: pinchTime, x: x)
            reportScale()
        case .ended, .cancelled, .failed:
            pinchTime = nil
            lastPan = .zero
        default:
            break
        }
        updateViewport()
        if gesture.state == .ended { onViewportCommit?(viewport) }
    }

    @objc private func pan(_ gesture: TimelineTouchPan) {
        guard rangeDragAnchor == nil else { return }
        let translation = gesture.translation(in: self)
        let location = gesture.location(in: self)
        pointerLocation = gesture.usesPointer && gesture.state != .cancelled && gesture.state != .failed ? location : nil
        let startPoint = gesture.initialLocation ?? CGPoint(x: location.x - translation.x, y: location.y - translation.y)
        let fingerDelta = gesture.usesFinger ? Double((location.x - startPoint.x) / viewport.scale) : nil
        if gesture.usesFinger, let editingClip = clipDrag?.clip ?? markerDrag?.clip,
           content?.isClipSelected(editingClip.id) != true {
            clipDrag = nil
            markerDrag = nil
            lastPan = translation
        }
        if gesture.state == .began {
            touchOwnsAudioResize = false
            if gesture.numberOfTouches == 1, pinchTime == nil, !scrollOwnsAudioResize,
               let track = audioTrack(at: startPoint, gripOnly: true) {
                touchOwnsAudioResize = beginAudioTrackResize(track)
            }
        }
        if touchOwnsAudioResize {
            handleAudioTrackTouch(gesture, translation: translation.y)
            return
        }
        if scrollOwnsAudioResize { return }
        switch gesture.state {
        case .began:
            lastPan = .zero
            userNavigatedUntil = .now.addingTimeInterval(2)
            if gesture.numberOfTouches == 1, pinchTime == nil, let hit = marker(at: startPoint),
               !gesture.usesFinger || content?.isClipSelected(hit.clip.id) == true {
                becomeFirstResponder()
                if !gesture.usesFinger { onSelect?(hit.clip) }
                prepareSnap(excluding: hit.clip.id)
                markerDrag = MarkerDrag(clip: hit.clip, marker: hit.marker, time: hit.marker.time)
            } else if gesture.numberOfTouches == 1, pinchTime == nil,
                      let hit = clipHit(at: startPoint, forFinger: gesture.usesFinger),
                      !gesture.usesFinger || content?.isClipSelected(hit.clip.id) == true {
                becomeFirstResponder()
                let clip = hit.clip
                let time = timelineTime(at: startPoint.x)
                let left = max(labelWidth, screenX(clip.start))
                let right = min(bounds.width, max(screenX(clip.end), screenX(clip.start) + 5))
                let leading = hit.edge == .start || (hit.edge == .move && startPoint.x < (left + right) / 2)
                if !gesture.usesFinger, content?.selectedLayer != clip.id {
                    onSelect?(clip)
                }
                prepareSnap(excluding: clip.id)
                dragOffsetAnchor = (CGPoint(x: leading ? left : right, y: hit.rect.minY), leading)
                clipDrag = .init(clip: clip, edge: hit.edge, time: time, trackID: clip.trackID,
                                 startTime: clip.startTime, endTime: clip.endTime,
                                 trimBoundary: content?.trimBoundary(for: clip, edge: hit.edge))
            }
            fallthrough
        case .changed:
            userNavigatedUntil = .now.addingTimeInterval(2)
            guard pinchTime == nil else {
                lastPan = translation
                return
            }
            if gesture.numberOfTouches > 1 {
                clipDrag = nil
                markerDrag = nil
            }
            if clipDrag != nil || markerDrag != nil {
                updateEditingDrag(at: location, fingerDelta: fingerDelta)
            } else {
                viewport.horizontal -= translation.x - lastPan.x
                viewport.vertical -= translation.y - lastPan.y
            }
        case .ended:
            if pinchTime == nil { updateEditingDrag(at: location, fingerDelta: fingerDelta) }
            if pinchTime == nil, let draft = markerDrag, draft.time.seconds != draft.marker.time.seconds {
                onMoveMarker?(draft.marker, draft.clip.id, draft.time)
            }
            markerDrag = nil
            if pinchTime == nil, let draft = clipDrag,
               draft.start != draft.clip.start || draft.end != draft.clip.end || draft.trackID != draft.clip.trackID {
                onEdit?(draft)
            }
            clipDrag = nil
        case .cancelled, .failed:
            clipDrag = nil
            markerDrag = nil
        default:
            break
        }
        lastPan = translation
        updateViewport()
        if gesture.state == .ended { onViewportCommit?(viewport) }
    }

    @objc private func scrollPointer(_ gesture: UIPanGestureRecognizer) {
        let delta = gesture.translation(in: self)
        gesture.setTranslation(.zero, in: self)
        if touchOwnsAudioResize || rangeDragAnchor != nil { return }
        let hasResizeModifier = !gesture.modifierFlags.isDisjoint(with: [.control, .command])
        if gesture.state == .began {
            scrollOwnsAudioResize = false
            scrollAudioCandidate = hasResizeModifier && !hasActiveEditGesture
                ? audioTrack(at: pointerLocation ?? gesture.location(in: self)) : nil
        }
        if let track = scrollAudioCandidate, delta != .zero {
            scrollAudioCandidate = nil
            if hasResizeModifier, abs(delta.y) >= abs(delta.x), !hasActiveEditGesture {
                scrollOwnsAudioResize = beginAudioTrackResize(track)
            }
        }
        if gesture.state == .ended || gesture.state == .cancelled || gesture.state == .failed {
            scrollAudioCandidate = nil
        }
        if scrollOwnsAudioResize {
            if hasResizeModifier, let resize = audioTrackResize {
                resizeAudioTrack(to: resize.height + delta.y / 2)
            }
            switch gesture.state {
            case .ended, .cancelled, .failed:
                finishAudioTrackResize(commit: gesture.state == .ended)
                scrollOwnsAudioResize = false
            default:
                break
            }
            return
        }
        userNavigatedUntil = .now.addingTimeInterval(2)
        if abs(delta.x) > 0 || contentRowsHeight > bounds.height - rulerHeight {
            viewport.horizontal -= delta.x
            viewport.vertical -= delta.y
        } else {
            viewport.horizontal -= delta.y
        }
        updateViewport()
        if gesture.state == .ended { onViewportCommit?(viewport) }
    }

    private func audioTrackHeight(_ track: TimelineAudioTrack) -> CGFloat {
        guard let content, content.isAudioTrackVisible(track) else { return 0 }
        if let resize = audioTrackResize, resize.track == track { return resize.height.rounded() }
        return CGFloat(content.audioTrackHeights[track])
    }

    private func audioHeader(_ track: TimelineAudioTrack) -> CGRect {
        let y = rulerHeight - viewport.vertical + (track == .waveform ? spectrumHeight : 0)
        return CGRect(x: 0, y: y, width: labelWidth, height: audioTrackHeight(track))
    }

    private func audioTrack(at point: CGPoint, gripOnly: Bool = false) -> TimelineAudioTrack? {
        guard bounds.contains(point), point.x < labelWidth, point.y >= rulerHeight else { return nil }
        return TimelineAudioTrack.allCases.first { track in
            let header = audioHeader(track)
            guard header.height > 0, header.contains(point) else { return false }
            return !gripOnly || (header.maxY <= bounds.maxY && point.y >= header.maxY - audioResizeGripHeight)
        }
    }

    private func beginAudioTrackResize(_ track: TimelineAudioTrack) -> Bool {
        guard audioTrackResize == nil, let content, content.isAudioTrackVisible(track) else { return false }
        let height = content.audioTrackHeights[track]
        audioTrackResize = AudioTrackResize(track: track, originalHeight: height,
                                           originalVerticalOffset: viewport.vertical, height: CGFloat(height))
        userNavigatedUntil = .now.addingTimeInterval(2)
        return true
    }

    private func handleAudioTrackTouch(_ gesture: TimelineTouchPan, translation: CGFloat) {
        switch gesture.state {
        case .began, .changed, .ended:
            if gesture.numberOfTouches > 1 {
                finishAudioTrackResize(commit: false)
            } else if let resize = audioTrackResize {
                resizeAudioTrack(to: CGFloat(resize.originalHeight) + translation)
            }
            if gesture.state == .ended {
                finishAudioTrackResize(commit: true)
                touchOwnsAudioResize = false
            }
        case .cancelled, .failed:
            finishAudioTrackResize(commit: false)
            touchOwnsAudioResize = false
        default:
            break
        }
    }

    private func resizeAudioTrack(to height: CGFloat) {
        guard let resize = audioTrackResize else { return }
        userNavigatedUntil = .now.addingTimeInterval(2)
        let range = TimelineAudioTrackHeights.range
        let next = min(CGFloat(range.upperBound), max(CGFloat(range.lowerBound), height))
        audioTrackResize?.height = next
        if next.rounded() != resize.height.rounded() {
            refreshAudioTrackLayout(verticalOffset: resize.originalVerticalOffset)
        }
    }

    private func finishAudioTrackResize(commit: Bool) {
        guard let resize = audioTrackResize else { return }
        audioTrackResize = nil
        if commit {
            commitAudioTrackHeight(resize.track, height: Int(resize.height.rounded()))
        }
        refreshAudioTrackLayout(verticalOffset: resize.originalVerticalOffset)
    }

    private func commitAudioTrackHeight(_ track: TimelineAudioTrack, height: Int) {
        guard let previous = content?.audioTrackHeights[track] else { return }
        let range = TimelineAudioTrackHeights.range
        let next = min(range.upperBound, max(range.lowerBound, height))
        guard next != previous else { return }
        content?.audioTrackHeights[track] = next
        onAudioTrackHeightChanged?(track, next)
    }

    private func refreshAudioTrackLayout(verticalOffset: CGFloat) {
        let maximum = max(0, contentRowsHeight - max(0, bounds.height - rulerHeight))
        viewport.vertical = min(maximum, max(0, verticalOffset))
        tabState?.viewport = viewport
        accessibilityGeometryDirty = true
        setNeedsDisplay()
    }

    @objc private func tapped(_ gesture: UITapGestureRecognizer) {
        becomeFirstResponder()
        let point = gesture.location(in: self)
        if point.x < labelWidth, let lane = row(at: point.y) {
            if point.x <= 21, hasMarkers(lane) {
                onCollapse?(lane.id)
            } else {
                onSelectTrack?(lane.id)
            }
            return
        }
        guard point.x >= labelWidth else { return }
        if !isRulerPoint(point), let item = visibleSpeechItems().first(where: { speechRect($0).contains(point) }) {
            onSpeechSelection?(item)
        } else if let marker = marker(at: point) {
            onSelect?(marker.clip)
            onSeek?(marker.marker.time)
        } else if content?.classic != true, let clip = clipHit(at: point)?.clip {
            onSelect?(clip)
        } else if content?.playbackRange != nil, isRulerPoint(point) || clipHit(at: point) == nil {
            onClearRangeAndSeek?(min(duration, max(0, timelineTime(at: point.x))))
        } else {
            finishSeek(timelineTime(at: point.x))
        }
    }

    private func finishSeek(_ time: Double) {
        let kind: KoumoriPrediction.Boundary.Kind? = content?.classic == true
            ? (content?.classicStart == nil ? .start : .end) : nil
        onSeek?(snapped(time, kind: kind).anchor)
    }

    private func updateEditingDrag(at point: CGPoint, fingerDelta: Double?) {
        if var draft = markerDrag {
            let placement = snapped(timelineTime(at: point.x), excluding: draft.clip.id)
                .clamped(minimum: draft.clip.start, maximum: draft.clip.end,
                         preserving: [draft.clip.startTime, draft.clip.endTime])
            draft.time = placement.anchor
            draft.snapTarget = placement.target
            markerDrag = draft
        } else if var draft = clipDrag {
            updateDrag(&draft, point: point, fingerDelta: fingerDelta)
            clipDrag = draft
        }
    }

    private func updateDrag(_ draft: inout TimelineViewportContent.Drag, point: CGPoint, fingerDelta: Double?) {
        let minimumDuration = min(0.001, draft.clip.end - draft.clip.start)
        let pointerTime = timelineTime(at: point.x)
        let original = draft.clip
        let subtitle = original.scene == nil || original.scene?.subtitleId != nil
        switch draft.edge {
        case .start:
            let time = fingerDelta.map { original.start + $0 } ?? pointerTime
            let placement = TimelineSnapPlacement.trim(at: time, boundary: draft.trimBoundary, startEdge: true,
                                                       placement: snapped(time, excluding: original.id, kind: subtitle ? .start : nil))
                .clamped(maximum: draft.end - minimumDuration, preserving: [original.startTime])
            draft.startTime = placement.anchor
            draft.snapTarget = placement.target
        case .end:
            let time = fingerDelta.map { original.end + $0 } ?? pointerTime
            let placement = TimelineSnapPlacement.trim(at: time, boundary: draft.trimBoundary, startEdge: false,
                                                       placement: snapped(time, excluding: original.id, kind: subtitle ? .end : nil))
                .clamped(minimum: draft.start + minimumDuration, preserving: [original.endTime])
            draft.endTime = placement.anchor
            draft.snapTarget = placement.target
        case .move:
            let length = original.end - original.start
            let unadjusted = max(0, original.start + (fingerDelta ?? (pointerTime - draft.time)))
            let fromStart = snapCandidate(unadjusted, excluding: original.id, kind: subtitle ? .start : nil)
            let fromEnd = snapCandidate(unadjusted + length, excluding: original.id, kind: subtitle ? .end : nil)
            let placement = TimelineSnapPlacement.move(start: unadjusted, length: length, startTarget: fromStart,
                                                      endTarget: fromEnd, fallback: stepped(unadjusted))
            draft.startTime = placement.anchorsEnd ? nil : placement.anchor
            draft.endTime = placement.anchorsEnd ? placement.anchor : nil
            draft.snapTarget = placement.target
            draft.trackID = row(at: point.y)?.id ?? draft.trackID
            if draft.snapTarget != nil, let track = content?.tracks.first(where: { $0.id == draft.trackID }),
               track.clips.contains(where: { $0.id != original.id && draft.overlaps($0) }) {
                draft.snapTarget = nil
            }
        }
    }

    private func prepareSnap(excluding id: String) {
        guard let content else { return }
        dragSnapPoints = regularSnapPoints(content, excluding: id)
    }

    private func regularSnapPoints(_ content: TimelineViewportContent, excluding id: String?) -> [MediaTimestamp] {
        content.tracks.flatMap(\.clips).filter { $0.id != id }
            .flatMap { [$0.startTime, $0.endTime] }.sorted { $0.seconds < $1.seconds }
    }

    private func snapped(_ time: Double, excluding id: String? = nil,
                         kind: KoumoriPrediction.Boundary.Kind? = nil) -> TimelineSnapPlacement {
        let safe = min(duration, max(0, time))
        let target = snapCandidate(safe, excluding: id, kind: kind)
        return TimelineSnapPlacement(anchor: target ?? MediaTimestamp(seconds: stepped(safe)), isSnapped: target != nil)
    }

    private func stepped(_ time: Double) -> Double {
        guard content?.step == true else { return time }
        let interval = viewport.rulerInterval / 5
        return min(duration, (time / interval).rounded() * interval)
    }

    private func snapCandidate(_ safe: Double, excluding id: String?,
                               kind: KoumoriPrediction.Boundary.Kind? = nil) -> MediaTimestamp? {
        guard let content else { return nil }
        let tolerance = min(0.25, 10 / Double(viewport.scale))
        let points = id == nil ? snapPoints : dragSnapPoints
        var candidate = content.snap ? TimelineViewportState.snapped(safe, to: points, tolerance: tolerance, seconds: \.seconds) : nil
        if let kind, let boundaries = content.modelBoundaries,
           let point = TimelineViewportState.snapped(safe + content.audioOffset,
                    to: kind == .start ? boundaries.starts : boundaries.ends,
                    tolerance: min(content.maximumModelSnap, 8 / Double(viewport.scale)), seconds: \.self) {
            let projectTime = point - content.audioOffset
            if projectTime >= 0, candidate.map({ abs(projectTime - safe) < abs($0.seconds - safe) }) ?? true {
                candidate = MediaTimestamp(seconds: projectTime)
            }
        }
        if let candidate { return candidate }
        if content.audioSnap, let audio = content.audio,
           let boundary = audio.energyBoundary(around: safe + content.audioOffset, tolerance: tolerance) {
            let projectTime = boundary - content.audioOffset
            return projectTime >= 0 ? MediaTimestamp(seconds: projectTime) : nil
        }
        return nil
    }

    private func reportScale() {
        let value = viewport.scale
        DispatchQueue.main.async { [weak self] in self?.onScale?(value) }
    }

    private func restoreViewport(from state: TimelineTabState?) -> Bool {
        guard tabState !== state else { return false }
        tabState = state
        previousZoom = nil
        guard let state else { return false }
        viewport = state.viewport ?? TimelineViewportState()
        guard state.viewport != nil else { return false }
        userNavigatedUntil = .now.addingTimeInterval(2)
        reportScale()
        return true
    }

    private func clampViewport() {
        guard let content, bounds.width > labelWidth, bounds.height > rulerHeight else { return }
        revealPendingSubtitle(in: content)
        viewport.clamp(duration: duration, width: timeWidth,
                       contentHeight: contentRowsHeight, height: bounds.height - rulerHeight)
        tabState?.viewport = viewport
    }

    private func revealPendingSubtitle(in content: TimelineViewportContent) {
        guard let tabState, let layerID = tabState.pendingSubtitleLayerID else { return }
        tabState.pendingSubtitleLayerID = nil
        guard content.selectedLayer == layerID else { return }

        let visibleHeight = bounds.height - rulerHeight
        var top = audioHeight
        for row in content.tracks {
            if let clip = row.clips.first(where: { $0.id == layerID }) {
                viewport.horizontal = ((clip.start + clip.end) / 2) * viewport.scale - timeWidth / 2
                if top < viewport.vertical {
                    viewport.vertical = top
                } else if top + clipHeight > viewport.vertical + visibleHeight {
                    viewport.vertical = max(top + clipHeight - visibleHeight, 0)
                }
                userNavigatedUntil = .now.addingTimeInterval(2)
                accessibilityGeometryDirty = true
                return
            }
            top += rowHeight(row)
        }
    }

    private func updateViewport() {
        clampViewport()
        accessibilityGeometryDirty = true
        refreshAudioDetail()
        setNeedsDisplay()
    }

    private func refreshAudioDetail() {
        guard window != nil, let content, let audio = content.audio, let url = audio.sourceURL,
              Double(timeWidth / viewport.scale) <= 30 else {
            if detailKey != nil {
                detailTask?.cancel()
                detailKey = nil
                detail = nil
            }
            return
        }
        let needsWave = content.wave && Double(viewport.scale) * audio.peakSeconds > 1
        let needsSpectrum = content.spectrum && audio.columnSeconds > audio.finestColumnSeconds &&
            Double(viewport.scale) * audio.columnSeconds > 1
        guard needsWave || needsSpectrum else {
            detailTask?.cancel()
            detailKey = nil
            detail = nil
            return
        }
        let rate = Double(TimelineAudioAnalysis.sampleRate)
        let first = max(0, Int(floor((viewport.time(at: 0) + content.audioOffset) * rate)))
        let end = min(Int(ceil(audio.duration * rate)),
                      Int(ceil((viewport.time(at: timeWidth) + content.audioOffset) * rate)))
        guard end > first else { return }
        if let detail, detail.covers.lowerBound <= first, detail.covers.upperBound >= end,
           !needsSpectrum || detail.spectrum != nil { return }
        let buffer = TimelineAudioAnalysis.sampleRate * 2
        let startBucket = max(0, first / buffer - 1)
        let endBucket = end / buffer + 2
        let request = AudioDetailKey(id: audio.id, range: (startBucket * buffer)..<(endBucket * buffer),
                                     includesSpectrum: needsSpectrum)
        guard detailKey != request else { return }
        detailTask?.cancel()
        detailKey = request
        detailTask = Task(priority: .utility) { [weak self] in
            do {
                try await Task.sleep(for: .milliseconds(80))
                let samples = try await WaveformReader.detail(from: url, trackID: audio.trackID, samples: request.range,
                                                              spectrumRecipe: needsSpectrum ? audio.recipe : nil)
                guard !Task.isCancelled, self?.detailKey == request else { return }
                self?.detail = samples
                self?.setNeedsDisplay()
            } catch is CancellationError {
            } catch {
                // The full-resolution peak pyramid covers media without a readable local PCM window.
            }
        }
    }

    private func timelineTime(at x: CGFloat) -> Double {
        viewport.time(at: x - labelWidth)
    }

    private func screenX(_ time: Double) -> CGFloat {
        labelWidth + viewport.x(for: time)
    }

    private func hasMarkers(_ row: TimelineViewportContent.Track) -> Bool {
        row.clips.contains { !$0.markers.isEmpty }
    }

    private func rowHeight(_ row: TimelineViewportContent.Track) -> CGFloat {
        guard hasMarkers(row), content?.collapsed.contains(row.id) != true else { return clipHeight }
        return clipHeight + markerHeight
    }

    private func row(at y: CGFloat, clipsOnly: Bool = false) -> TimelineViewportContent.Track? {
        guard y >= rulerHeight else { return nil }
        var rowY = rulerHeight + audioHeight - viewport.vertical
        for row in content?.tracks ?? [] {
            let height = rowHeight(row)
            if y >= rowY, y < rowY + height {
                return !clipsOnly || y < rowY + clipHeight ? row : nil
            }
            rowY += height
        }
        return nil
    }

    private func clipHit(at point: CGPoint, forFinger: Bool = false)
        -> (clip: TimelineViewportContent.Clip, edge: TimelineViewportContent.Drag.Edge, rect: CGRect)? {
        guard bounds.contains(point), point.x >= labelWidth, point.y >= rulerHeight else { return nil }
        var y = rulerHeight + audioHeight - viewport.vertical
        for row in content?.tracks ?? [] {
            if point.y >= y + 2, point.y < y + clipHeight - 2 {
                for clip in row.clips {
                    let start = screenX(clip.start)
                    let end = screenX(clip.end)
                    var left = start - 2
                    var right = max(end, start + 5)
                    guard left <= point.x, point.x <= right else { continue }
                    var edge = TimelineViewportContent.Drag.Edge.move
                    if forFinger {
                        let third = (right - start) / 3
                        if point.x < start + third {
                            edge = .start
                        } else if point.x >= right - third {
                            edge = .end
                        }
                    } else if content?.selectedLayer == clip.id, end - start > 24 {
                        if point.x <= start + 10 {
                            edge = .start
                            right = start + 10
                        } else if point.x >= end - 10 {
                            edge = .end
                            left = end - 10
                        } else {
                            left = start + 10
                            right = end - 10
                        }
                    }
                    let rect = CGRect(x: left, y: y + 2, width: right - left, height: clipHeight - 4)
                    let lanes = CGRect(x: labelWidth, y: rulerHeight, width: timeWidth, height: max(0, bounds.height - rulerHeight))
                    return (clip, edge, rect.intersection(lanes))
                }
                return nil
            }
            y += rowHeight(row)
        }
        return nil
    }

    func pointerInteraction(_ interaction: UIPointerInteraction, regionFor request: UIPointerRegionRequest,
                            defaultRegion: UIPointerRegion) -> UIPointerRegion? {
        if let drag = clipDrag {
            return clipPointerRegion(for: drag.edge, rect: bounds)
        }
        guard pinchTime == nil, markerDrag == nil, let hit = clipHit(at: request.location) else {
            return nil
        }
        return clipPointerRegion(for: hit.edge, rect: hit.rect)
    }

    private func clipPointerRegion(for edge: TimelineViewportContent.Drag.Edge, rect: CGRect) -> UIPointerRegion {
        let state = TimelineClipPointerState(edge: edge, dragging: clipDrag != nil)
        let region = UIPointerRegion(rect: rect, identifier: state)
        if state.dragging {
            region.latchingAxes = edge == .move ? [.horizontal, .vertical] : .horizontal
        }
        return region
    }

    func pointerInteraction(_ interaction: UIPointerInteraction, styleFor region: UIPointerRegion) -> UIPointerStyle? {
        guard let state = region.identifier as? TimelineClipPointerState else { return nil }
        return state.dragging
            ? UIPointerStyle(shape: .roundedRect(CGRect(x: 0, y: 0, width: 8, height: 8), radius: 4))
            : UIPointerStyle.system()
    }

    @objc private func hoverPointer(_ gesture: UIHoverGestureRecognizer) {
        pointerLocation = gesture.state == .began || gesture.state == .changed ? gesture.location(in: self) : nil
        updatePointerMarks()
    }

    private func updatePointerMarks() {
        guard let point = pointerLocation, bounds.contains(point), pinchTime == nil, markerDrag == nil,
              let edge = clipDrag?.edge ?? clipHit(at: point)?.edge else {
            pointerMarks.isHidden = true
            return
        }
        pointerMarks.show(at: point, edge: edge)
    }

    private func marker(at point: CGPoint) -> (clip: TimelineViewportContent.Clip, marker: SceneTimelineMarker)? {
        guard point.y >= rulerHeight else { return nil }
        var y = rulerHeight + audioHeight - viewport.vertical
        for row in content?.tracks ?? [] {
            let height = rowHeight(row)
            if point.y >= y + clipHeight, point.y < y + height {
                let target = timelineTime(at: point.x)
                let markers = row.clips.flatMap { clip in clip.markers.map { (clip, $0) } }
                return markers.filter { abs($0.1.time.seconds - target) < 8 / Double(viewport.scale) }
                    .min { abs($0.1.time.seconds - target) < abs($1.1.time.seconds - target) }
            }
            y += height
        }
        return nil
    }

    override func draw(_ rectangle: CGRect) {
        guard let context = UIGraphicsGetCurrentContext(), let content else { return }
        let timeArea = CGRect(x: labelWidth, y: 0, width: timeWidth, height: bounds.height)
        let lanes = CGRect(x: 0, y: rulerHeight, width: bounds.width, height: max(0, bounds.height - rulerHeight))
        context.saveGState()
        context.clip(to: lanes)
        drawLanes(content, context: context)
        context.restoreGState()
        context.saveGState()
        context.clip(to: timeArea)
        fill(CGRect(x: labelWidth, y: 0, width: timeWidth, height: rulerHeight), UIColor(WorkbenchTheme.inset))
        drawPlaybackRange(rangeDraft ?? content.playbackRange, context: context)
        drawRuler(context: context)
        drawSelection(content, context: context)
        line(context, x: screenX(content.playhead), from: 0, to: bounds.height, color: playheadColor)
        if let start = content.classicStart {
            line(context, x: screenX(start), from: rulerHeight, to: bounds.height,
                 color: .systemCyan, dashed: true)
        }
        if let target = clipDrag?.snapTarget ?? markerDrag?.snapTarget {
            drawSnapGuide(at: target, context: context)
        }
        context.restoreGState()
        fill(CGRect(x: 0, y: 0, width: labelWidth, height: rulerHeight), UIColor(WorkbenchTheme.inset))
        drawText("轨道", at: CGPoint(x: 10, y: 6), size: 12, color: .secondaryLabel)
        line(context, x: labelWidth, from: 0, to: bounds.height, color: UIColor(WorkbenchTheme.separator))
        if content.showsDragOffset { drawDragOffset() }
        if accessibilityGeometryDirty {
            rebuildAccessibility(content)
            updatePointerMarks()
            if clipDrag == nil { clipPointer.invalidate() }
            accessibilityGeometryDirty = false
        }
    }

    private func drawLanes(_ content: TimelineViewportContent, context: CGContext) {
        for track in TimelineAudioTrack.allCases {
            let header = audioHeader(track)
            guard header.height > 0, header.minY < bounds.height, header.maxY > rulerHeight else { continue }
            drawAudioBand(header, title: track.title(locale: content.audioTrackLocale), context: context)
            guard let audio = content.audio else { continue }
            switch track {
            case .spectrogram:
                if let image = spectrum(for: audio, content: content) {
                    UIImage(cgImage: image).draw(in: CGRect(x: labelWidth, y: header.minY, width: timeWidth, height: header.height))
                }
            case .waveform:
                drawWaveform(audio, y: header.minY, height: header.height, gain: content.waveformGain,
                             offset: content.audioOffset, color: UIColor(StyleColor.color(content.palette.wave)), context: context)
            }
        }
        drawSpeech(content, context: context)
        var y = rulerHeight + audioHeight - viewport.vertical
        for (index, row) in content.tracks.enumerated() {
            let height = rowHeight(row)
            defer { y += height }
            guard y < bounds.height, y + height >= rulerHeight else { continue }
            let visible = !content.disabledTracks.contains(row.id)
            let tint = UIColor(index.isMultiple(of: 2) ? WorkbenchTheme.accent : WorkbenchTheme.secondaryTrack)
                .withAlphaComponent(visible ? 1 : 0.45)
            let bg = UIColor(row.id == content.selectedTrack ? WorkbenchTheme.panel : WorkbenchTheme.inset)
            fill(CGRect(x: 0, y: y, width: labelWidth, height: height), bg)
            fill(CGRect(x: labelWidth, y: y, width: timeWidth, height: height),
                 index.isMultiple(of: 2) ? UIColor(WorkbenchTheme.canvas) : UIColor(WorkbenchTheme.inset))
            let prefix = !visible ? "○  " : hasMarkers(row) ? (content.collapsed.contains(row.id) ? "›  " : "⌄  ") : ""
            context.saveGState()
            context.clip(to: CGRect(x: 0, y: y, width: labelWidth - 4, height: height))
            drawText(prefix + row.name, at: CGPoint(x: 8, y: y + 9), size: 12, color: tint)
            context.restoreGState()
            let activeFill = UIColor(StyleColor.color(content.palette.selected))
            let inactiveFill = UIColor(StyleColor.color(content.palette.inactive))
            horizontalLine(context, y: y + height)
            context.saveGState()
            context.clip(to: CGRect(x: labelWidth, y: y, width: timeWidth, height: height))
            for clip in row.clips where clip.id != clipDrag?.clip.id {
                let selected = content.isClipSelected(clip.id)
                drawClip(clip, start: clip.start, end: clip.end, y: y, tint: tint, fill: selected ? activeFill : inactiveFill,
                         isSelected: selected, context: context)
            }
            if let draft = clipDrag, draft.trackID == row.id {
                drawClip(draft.clip, start: draft.start, end: draft.end, y: y, tint: tint, fill: activeFill,
                         isSelected: true, context: context)
            }
            if height > clipHeight {
                for clip in row.clips {
                    for marker in clip.markers {
                        let time = markerDrag?.marker == marker && markerDrag?.clip.id == clip.id
                            ? (markerDrag?.time.seconds ?? marker.time.seconds) : marker.time.seconds
                        drawMarker(x: screenX(time), y: y + clipHeight + markerHeight / 2, tint: tint)
                    }
                }
            }
            context.restoreGState()
        }
    }

    private var speechTop: CGFloat { rulerHeight + spectrumHeight + waveHeight - viewport.vertical }

    private func visibleSpeechItems() -> [SpeechTimelineItem] {
        guard speechTop + speechHeight > rulerHeight, speechTop < bounds.height else { return [] }
        return content?.speech?.visible(from: timelineTime(at: labelWidth), to: timelineTime(at: bounds.maxX)) ?? []
    }

    private func speechRect(_ item: SpeechTimelineItem) -> CGRect {
        let x = screenX(item.start)
        return CGRect(x: x, y: speechTop + CGFloat(item.lane) * clipHeight + 2,
                      width: max(2, screenX(item.end) - x), height: clipHeight - 4)
    }

    private func drawSpeech(_ content: TimelineViewportContent, context: CGContext) {
        guard speechHeight > 0 else { return }
        let bounds = CGRect(x: 0, y: speechTop, width: self.bounds.width, height: speechHeight)
        fill(bounds, UIColor(WorkbenchTheme.inset))
        context.saveGState()
        context.clip(to: CGRect(x: 0, y: speechTop, width: labelWidth, height: speechHeight))
        drawText(String(localized: "多人声"), at: CGPoint(x: 8, y: speechTop + 9), size: 12, color: .secondaryLabel)
        context.restoreGState()
        for item in visibleSpeechItems() {
            let frame = speechRect(item)
            let tint = UIColor(StyleColor.color(item.speaker.color))
            context.saveGState()
            context.clip(to: CGRect(x: labelWidth, y: speechTop, width: timeWidth, height: speechHeight).intersection(frame))
            fill(frame, tint.withAlphaComponent(item.id == content.speechFocus ? 0.52 : 0.22))
            fill(CGRect(x: frame.minX, y: frame.minY, width: 2, height: frame.height), tint)
            drawText(item.speaker.name, at: CGPoint(x: max(labelWidth, frame.minX) + 5, y: frame.minY + 6),
                     size: 12, color: .label)
            context.restoreGState()
        }
        horizontalLine(context, y: bounds.maxY)
    }

    private func drawClip(_ clip: TimelineViewportContent.Clip, start: Double, end: Double, y: CGFloat,
                          tint: UIColor, fill: UIColor, isSelected: Bool, context: CGContext) {
        let x = screenX(start)
        let width = max(5, screenX(end) - x)
        guard x + width >= labelWidth, x <= bounds.width else { return }
        let rectangle = CGRect(x: x, y: y + 3, width: width, height: clipHeight - 6)
        let shape = UIBezierPath(roundedRect: rectangle, cornerRadius: 4)
        fill.setFill()
        shape.fill()
        tint.withAlphaComponent(isSelected ? 1 : 0.43).setStroke()
        shape.lineWidth = isSelected ? 1.5 : 1
        shape.stroke()
        guard width > 12 else { return }
        context.saveGState()
        context.clip(to: rectangle.insetBy(dx: 2, dy: 1))
        drawText(clip.title, at: CGPoint(x: max(labelWidth + 5, x + 5), y: y + 9),
                 size: 11, color: .label)
        context.restoreGState()
    }

    private func drawMarker(x: CGFloat, y: CGFloat, tint: UIColor) {
        guard x >= labelWidth, x <= bounds.width else { return }
        let shape = UIBezierPath()
        shape.move(to: CGPoint(x: x, y: y - 4))
        shape.addLine(to: CGPoint(x: x + 4, y: y))
        shape.addLine(to: CGPoint(x: x, y: y + 4))
        shape.addLine(to: CGPoint(x: x - 4, y: y))
        shape.close()
        tint.setFill()
        shape.fill()
    }

    private func drawAudioBand(_ header: CGRect, title: String, context: CGContext) {
        fill(CGRect(x: 0, y: header.minY, width: bounds.width, height: header.height), UIColor(WorkbenchTheme.inset))
        drawText(title, at: CGPoint(x: 8, y: header.minY + 6), size: 11, color: .secondaryLabel)
        fill(CGRect(x: header.midX - 12, y: header.maxY - 6, width: 24, height: 2), .tertiaryLabel)
        horizontalLine(context, y: header.maxY)
    }

    private func drawWaveform(_ audio: TimelineAudioAnalysis, y: CGFloat, height: CGFloat, gain: Double,
                              offset: Double, color: UIColor, context: CGContext) {
        let midpoint = y + height / 2
        let half = height * 0.47
        context.setStrokeColor(color.cgColor)
        context.setLineWidth(1)
        for column in 0..<Int(timeWidth) {
            let start = viewport.time(at: CGFloat(column)) + offset
            let end = viewport.time(at: CGFloat(column + 1)) + offset
            guard let peak = detail?.peak(from: start, to: end) ?? audio.peak(from: start, to: end) else { continue }
            let maximum = min(1, max(-1, Double(peak.maximum) * gain))
            let minimum = min(1, max(-1, Double(peak.minimum) * gain))
            let x = labelWidth + CGFloat(column) + 0.5
            context.move(to: CGPoint(x: x, y: midpoint - maximum * half - 0.2))
            context.addLine(to: CGPoint(x: x, y: midpoint - minimum * half + 0.2))
        }
        context.strokePath()
    }

    private func spectrum(for audio: TimelineAudioAnalysis, content: TimelineViewportContent) -> CGImage? {
        let width = max(1, Int(timeWidth))
        let start = viewport.time(at: 0) + content.audioOffset
        let gain = content.spectrumBrightness
        let contrast = content.spectrumContrast
        let detailOffset = detail.map { Double($0.startSample) / Double(TimelineAudioAnalysis.sampleRate) } ?? 0
        let end = start + Double(timeWidth / viewport.scale)
        let local = detail?.spectrum.flatMap {
            start >= detailOffset && min(end, audio.duration) <= detailOffset + $0.duration ? $0 : nil
        }
        let sourceAudio = local ?? audio
        let sourceStart = local == nil ? start : start - detailOffset
        let key = SpectrumImageKey(id: sourceAudio.id, width: width, start: sourceStart, scale: viewport.scale,
                                   gain: gain, contrast: contrast, palette: content.palette)
        if key == spectrumKey { return spectrumImage }
        spectrumKey = key
        let rows = sourceAudio.frequencyRows
        let source = sourceAudio.spectrumColumns(for: 1 / Double(viewport.scale))
        let columns = source.data.count / rows
        let low = spectrumColor(content.palette.low)
        let middle = spectrumColor(content.palette.middle)
        let high = spectrumColor(content.palette.high)
        let palette = (0..<256).map { value -> (UInt8, UInt8, UInt8) in
            let normalized = min(1.0, max(0.0, (Double(value) / 255 - 0.5) * contrast + 0.5 + gain))
            let amount = normalized * 2
            let blend = amount < 1 ? interpolate(low, middle, amount) : interpolate(middle, high, amount - 1)
            return (UInt8(blend.0 * 255), UInt8(blend.1 * 255), UInt8(blend.2 * 255))
        }
        var image = Data(count: width * rows * 4)
        source.data.withUnsafeBytes { input in
            image.withUnsafeMutableBytes { output in
                let levels = input.bindMemory(to: UInt8.self)
                let pixels = output.bindMemory(to: UInt8.self)
                for x in 0..<width {
                    let time = sourceStart + Double(x) / Double(viewport.scale)
                    let column = Int(floor(time / source.seconds))
                    for y in 0..<rows {
                        let value = (0..<columns).contains(column) ? levels[column * rows + rows - y - 1] : 0
                        let color = palette[Int(value)]
                        let pixel = (y * width + x) * 4
                        pixels[pixel] = color.0
                        pixels[pixel + 1] = color.1
                        pixels[pixel + 2] = color.2
                        pixels[pixel + 3] = 255
                    }
                }
            }
        }
        let provider = CGDataProvider(data: image as CFData)
        spectrumImage = provider.flatMap {
            CGImage(width: width, height: rows, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: width * 4,
                    space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.noneSkipLast.rawValue),
                    provider: $0, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
        }
        return spectrumImage
    }

    private func drawRuler(context: CGContext) {
        let interval = viewport.rulerInterval
        let minor = interval / 5
        let start = max(0, Int(ceil(viewport.time(at: 0) / minor)))
        let end = max(start, Int(floor(viewport.time(at: timeWidth) / minor)))
        for tick in start...end {
            let time = Double(tick) * minor
            let x = screenX(time)
            if tick.isMultiple(of: 5) {
                line(context, x: x, from: rulerHeight - 7, to: bounds.height,
                     color: UIColor(WorkbenchTheme.separator).withAlphaComponent(0.65))
                let timestamp = MediaTimestamp(seconds: time).display
                let label = interval < 1 ? timestamp : SessionDuration.format(time)
                drawText(label, at: CGPoint(x: x + 4, y: 4), size: 10, color: .secondaryLabel, monospaced: true)
            } else {
                line(context, x: x, from: rulerHeight - 4, to: rulerHeight,
                     color: UIColor(WorkbenchTheme.separator))
            }
        }
        horizontalLine(context, y: rulerHeight)
    }

    private func drawPlaybackRange(_ range: TimelineRange?, context: CGContext) {
        guard let range else { return }
        let start = screenX(range.start)
        let end = screenX(range.end)
        let color = UIColor(WorkbenchTheme.accent)
        color.withAlphaComponent(WorkbenchDesign.shared.metric("timelineSelectionOpacity")).setFill()
        UIRectFillUsingBlendMode(CGRect(x: start, y: 0, width: max(0, end - start), height: bounds.height), .normal)
        line(context, x: start, from: 0, to: bounds.height, color: color)
        line(context, x: end, from: 0, to: bounds.height, color: color)
    }

    private func drawDragOffset() {
        guard let drag = clipDrag, let anchor = dragOffsetAnchor else { return }
        let delta = drag.edge == .end ? drag.end - drag.clip.end : drag.start - drag.clip.start
        guard let text = TimelineDragOffset.format(seconds: delta) else { return }
        let attributes: [NSAttributedString.Key: Any] = [
            .font: UIFont.monospacedDigitSystemFont(ofSize: 12, weight: .semibold),
            .foregroundColor: UIColor.label
        ]
        let textSize = (text as NSString).size(withAttributes: attributes)
        let inset: CGFloat = 4
        let padding: CGFloat = 7
        let availableWidth = timeWidth - inset * 2
        guard textSize.width + padding * 2 <= availableWidth else { return }
        let preferredWidth = ("-00:00:00.000" as NSString).size(withAttributes: attributes).width + padding * 2
        let width = min(availableWidth, max(preferredWidth, textSize.width + padding * 2))
        let height = textSize.height + 8
        let x = min(max(anchor.leading ? anchor.point.x : anchor.point.x - width, labelWidth + inset),
                    bounds.width - inset - width)
        let y = max(inset, anchor.point.y - height - inset)
        UIColor(WorkbenchTheme.panel).setFill()
        let badge = UIBezierPath(roundedRect: CGRect(x: x, y: y, width: width, height: height), cornerRadius: 5)
        badge.fill()
        UIColor(WorkbenchTheme.separator).setStroke()
        badge.lineWidth = 1
        badge.stroke()
        let textX = anchor.leading ? x + padding : x + width - padding - textSize.width
        (text as NSString).draw(at: CGPoint(x: textX, y: y + 4), withAttributes: attributes)
    }

    private func drawSelection(_ content: TimelineViewportContent, context: CGContext) {
        guard let clip = clipDrag?.clip ?? content.tracks.lazy.flatMap(\.clips)
            .first(where: { $0.id == content.selectedLayer }) else { return }
        line(context, x: screenX(clipDrag?.start ?? clip.start), from: 0, to: bounds.height,
             color: UIColor(StyleColor.color(content.palette.start)), width: 2)
        line(context, x: screenX(clipDrag?.end ?? clip.end), from: 0, to: bounds.height,
             color: UIColor(StyleColor.color(content.palette.end)), width: 2)
    }

    private func drawSnapGuide(at time: Double, context: CGContext) {
        let x = screenX(time)
        let height = bounds.height - rulerHeight - 2
        guard x >= labelWidth, x <= bounds.width, height > 0 else { return }
        context.setFillColor(UIColor(WorkbenchTheme.timelineSnapFill).cgColor)
        context.setStrokeColor(UIColor(WorkbenchTheme.timelineSnapBorder).cgColor)
        context.setLineWidth(1.5)
        context.addRect(CGRect(x: x - 2, y: rulerHeight + 1, width: 4, height: height))
        context.drawPath(using: .fillStroke)
    }

    private func rebuildAccessibility(_ content: TimelineViewportContent) {
        var items: [UIAccessibilityElement] = []
        let ruler = TimelineAccessibilityItem(accessibilityContainer: self)
        ruler.accessibilityLabel = "时间标尺"
        ruler.accessibilityValue = MediaTimestamp(seconds: content.playhead).display
        ruler.accessibilityTraits = .adjustable
        ruler.accessibilityFrameInContainerSpace = CGRect(x: labelWidth, y: 0, width: timeWidth, height: rulerHeight)
        ruler.adjust = { [weak self] delta in self?.onStep?(delta) }
        items.append(ruler)
        let laneBounds = CGRect(x: 0, y: rulerHeight, width: bounds.width, height: max(0, bounds.height - rulerHeight))
        for track in TimelineAudioTrack.allCases {
            let header = audioHeader(track).intersection(laneBounds)
            guard !header.isEmpty else { continue }
            let audio = TimelineAccessibilityItem(accessibilityContainer: self)
            audio.accessibilityIdentifier = track.accessibilityID
            audio.accessibilityLabel = track.title(locale: content.audioTrackLocale)
            audio.accessibilityValue = Int(audioTrackHeight(track)).formatted(.number.locale(content.audioTrackLocale))
            audio.accessibilityTraits = .adjustable
            audio.accessibilityFrameInContainerSpace = header
            audio.adjust = { [weak self] delta in
                guard let self, audioTrackResize == nil, let height = self.content?.audioTrackHeights[track] else { return }
                commitAudioTrackHeight(track, height: height + delta)
                refreshAudioTrackLayout(verticalOffset: viewport.vertical)
            }
            items.append(audio)
        }
        var y = rulerHeight + audioHeight - viewport.vertical
        let clipBounds = CGRect(x: labelWidth, y: rulerHeight, width: timeWidth, height: max(0, bounds.height - rulerHeight))
        for item in visibleSpeechItems() {
            let frame = speechRect(item).intersection(clipBounds)
            guard !frame.isNull else { continue }
            let label = TimelineAccessibilityItem(accessibilityContainer: self)
            label.accessibilityIdentifier = "timeline.speech.\(item.id)"
            label.accessibilityLabel = item.speaker.name
            label.accessibilityValue = MediaTimestamp(seconds: item.start).display
            label.accessibilityTraits = item.id == content.speechFocus ? [.button, .selected] : .button
            label.accessibilityFrameInContainerSpace = frame
            label.activate = { [weak self] in self?.onSpeechSelection?(item) }
            items.append(label)
        }
        for row in content.tracks {
            let height = rowHeight(row)
            defer { y += height }
            let frame = CGRect(x: 0, y: y, width: labelWidth, height: clipHeight).intersection(laneBounds)
            guard !frame.isNull else { continue }
            let label = TimelineAccessibilityItem(accessibilityContainer: self)
            label.accessibilityLabel = row.name
            if content.disabledTracks.contains(row.id) {
                label.accessibilityValue = String(localized: "轨道已禁用")
            }
            label.accessibilityTraits = row.id == content.selectedTrack ? [.button, .selected] : .button
            label.accessibilityFrameInContainerSpace = frame
            label.activate = { [weak self] in
                self?.becomeFirstResponder()
                self?.onSelectTrack?(row.id)
            }
            label.accessibilityCustomActions = onTrackMenu?(row.id).compactMap { $0.accessibilityItem() }
            items.append(label)
            for clip in row.clips {
                let x = screenX(clip.start)
                let rect = CGRect(x: x, y: y, width: max(5, screenX(clip.end) - x), height: clipHeight)
                    .intersection(clipBounds)
                guard !rect.isNull else { continue }
                let item = TimelineAccessibilityItem(accessibilityContainer: self)
                item.accessibilityLabel = clip.title
                item.accessibilityValue = MediaTimestamp(seconds: clip.start).display + " 至 " +
                    MediaTimestamp(seconds: clip.end).display
                let selected = content.selectedLayers.contains(clip.id) || clip.id == content.selectedLayer
                item.accessibilityTraits = selected ? [.button, .selected] : .button
                item.accessibilityFrameInContainerSpace = rect
                item.activate = { [weak self] in
                    self?.becomeFirstResponder()
                    self?.onSelect?(clip)
                }
                item.accessibilityCustomActions = onClipMenu?(clip).compactMap { $0.accessibilityItem() }
                items.append(item)
            }
        }
        accessibilityElements = items
    }

    private func spectrumColor(_ hex: String) -> (Double, Double, Double) {
        let color = UIColor(StyleColor.color(hex))
        var red = CGFloat.zero
        var green = CGFloat.zero
        var blue = CGFloat.zero
        color.getRed(&red, green: &green, blue: &blue, alpha: nil)
        return (Double(red), Double(green), Double(blue))
    }

    private func interpolate(_ start: (Double, Double, Double), _ end: (Double, Double, Double),
                             _ amount: Double) -> (Double, Double, Double) {
        (min(1, max(0, start.0 + (end.0 - start.0) * amount)),
         min(1, max(0, start.1 + (end.1 - start.1) * amount)),
         min(1, max(0, start.2 + (end.2 - start.2) * amount)))
    }

    private func fill(_ rectangle: CGRect, _ color: UIColor) {
        color.setFill()
        UIRectFill(rectangle)
    }

    private func horizontalLine(_ context: CGContext, y: CGFloat) {
        context.setStrokeColor(UIColor(WorkbenchTheme.separator).cgColor)
        context.setLineWidth(0.5)
        context.move(to: CGPoint(x: 0, y: y))
        context.addLine(to: CGPoint(x: bounds.width, y: y))
        context.strokePath()
    }

    private func line(_ context: CGContext, x: CGFloat, from start: CGFloat, to end: CGFloat,
                      color: UIColor, width: CGFloat = 1, dashed: Bool = false) {
        guard x >= labelWidth, x <= bounds.width else { return }
        context.saveGState()
        context.setStrokeColor(color.cgColor)
        context.setLineWidth(width)
        if dashed { context.setLineDash(phase: 0, lengths: [4, 3]) }
        context.move(to: CGPoint(x: x, y: start))
        context.addLine(to: CGPoint(x: x, y: end))
        context.strokePath()
        context.restoreGState()
    }

    private func drawText(_ text: String, at point: CGPoint, size: CGFloat, color: UIColor, monospaced: Bool = false) {
        let font = monospaced ? UIFont.monospacedDigitSystemFont(ofSize: size, weight: .regular) : UIFont.systemFont(ofSize: size)
        (text as NSString).draw(at: point, withAttributes: [.font: font, .foregroundColor: color])
    }

    private struct SpectrumImageKey: Equatable {
        let id: UUID
        let width: Int
        let start: Double
        let scale: CGFloat
        let gain: Double
        let contrast: Double
        let palette: TimelineViewportContent.Palette
    }

    private struct MarkerDrag {
        let clip: TimelineViewportContent.Clip
        let marker: SceneTimelineMarker
        var time: MediaTimestamp
        var snapTarget: Double?
    }

    private struct AudioDetailKey: Equatable {
        let id: UUID
        let range: Range<Int>
        let includesSpectrum: Bool
    }

    private struct AudioTrackResize {
        let track: TimelineAudioTrack
        let originalHeight: Int
        let originalVerticalOffset: CGFloat
        var height: CGFloat
    }
}

@MainActor
private final class TimelineAccessibilityItem: UIAccessibilityElement {
    var activate: (() -> Void)?
    var adjust: ((Int) -> Void)?

    override func accessibilityActivate() -> Bool {
        guard let activate else { return false }
        activate()
        return true
    }

    override func accessibilityIncrement() { adjust?(1) }
    override func accessibilityDecrement() { adjust?(-1) }
}

private final class TimelineKeyboardInputView: UIInputView {
    init() {
        super.init(frame: .zero, inputViewStyle: .default)
        allowsSelfSizing = true
        backgroundColor = .clear
        isUserInteractionEnabled = false
        heightAnchor.constraint(equalToConstant: 0).isActive = true
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is unavailable") }
}
