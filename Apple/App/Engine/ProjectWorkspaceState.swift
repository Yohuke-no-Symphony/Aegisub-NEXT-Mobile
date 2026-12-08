import Foundation

struct ProjectWorkspaceState: Codable, Equatable, Sendable {
    struct Timeline: Codable, Equatable, Sendable {
        var expandedAnimationClips: [SettingsJSON] = []
        var collapsedAnimationRows: [SettingsJSON] = []
        var collapsedTrackIds: [String] = []
    }

    struct Viewport: Codable, Equatable, Sendable {
        let startSeconds: Double
        let pixelsPerSecond: Double
        let verticalOffset: Double

        init(_ value: TimelineViewportState) {
            startSeconds = Double(value.time(at: 0))
            pixelsPerSecond = Double(value.scale)
            verticalOffset = Double(value.vertical)
        }

        var value: TimelineViewportState {
            .init(scale: pixelsPerSecond, horizontal: startSeconds * pixelsPerSecond, vertical: verticalOffset)
        }
    }

    enum Field: String, Codable, CaseIterable, Sendable {
        case loopPlayback, followPlayback, position, trackId, cueId, layerId
        case timeline, collapsedTrackIds, viewport, disabledPreviewTrackIds
    }

    var loopPlayback = false
    var followPlayback = true
    var position: MediaTimestamp?
    var trackId: String?
    var cueId: String?
    var layerId: String?
    var timeline = Timeline()
    var viewport: Viewport?
    var disabledPreviewTrackIds: [String] = []

    mutating func merge(_ other: Self, fields: Set<Field>) {
        for field in fields {
            switch field {
            case .loopPlayback: loopPlayback = other.loopPlayback
            case .followPlayback: followPlayback = other.followPlayback
            case .position: position = other.position
            case .trackId: trackId = other.trackId
            case .cueId: cueId = other.cueId
            case .layerId: layerId = other.layerId
            case .timeline: timeline = other.timeline
            case .collapsedTrackIds: timeline.collapsedTrackIds = other.timeline.collapsedTrackIds
            case .viewport: viewport = other.viewport
            case .disabledPreviewTrackIds: disabledPreviewTrackIds = other.disabledPreviewTrackIds
            }
        }
    }
}
