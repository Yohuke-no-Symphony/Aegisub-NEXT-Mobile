import SwiftUI

struct TimelineViewport: UIViewRepresentable {
    let content: TimelineViewportContent
    let zoom: ZoomRequest
    let onScale: (CGFloat) -> Void
    let onSeek: (Double) -> Void
    let onStep: (Int) -> Void
    let onSelect: (TimelineViewportContent.Clip) -> Void
    let onSelectTrack: (String) -> Void
    let onCollapse: (String) -> Void
    let onEdit: (TimelineViewportContent.Drag) -> Void
    let onMoveMarker: (SceneTimelineMarker, String, Double) -> Void
    let shortcuts: ClipHardwareShortcuts
    let onCopy: (() -> Void)?
    let onPaste: (() -> Void)?
    let onTrackMenu: (String) -> [TimelineMenuAction]
    let onClipMenu: (TimelineViewportContent.Clip) -> [TimelineMenuAction]

    struct ZoomRequest: Equatable {
        var id = UUID()
        var multiplier: CGFloat = 1
    }

    func makeUIView(context: Context) -> TimelineViewportView {
        TimelineViewportView()
    }

    func updateUIView(_ view: TimelineViewportView, context: Context) {
        view.onScale = onScale
        view.onSeek = onSeek
        view.onStep = onStep
        view.onSelect = onSelect
        view.onSelectTrack = onSelectTrack
        view.onCollapse = onCollapse
        view.onEdit = onEdit
        view.onMoveMarker = onMoveMarker
        view.shortcuts = shortcuts
        view.copyClips = onCopy
        view.pasteClips = onPaste
        view.onTrackMenu = onTrackMenu
        view.onClipMenu = onClipMenu
        view.update(content, zoom: zoom)
    }
}
