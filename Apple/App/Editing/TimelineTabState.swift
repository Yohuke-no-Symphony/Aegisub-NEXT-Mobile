import Foundation

@MainActor
final class TimelineTabState {
    var viewport: TimelineViewportState?
    var pendingSubtitleLayerID: String?
}
