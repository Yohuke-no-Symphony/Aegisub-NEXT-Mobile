import Foundation

@MainActor
final class TimelineTabState {
    var viewport: TimelineViewportState?
    var collapsedTracks: Set<String> = []
    var pendingSubtitleLayerID: String?
}
