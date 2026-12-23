import Foundation

struct TimelineViewportContent {
    var revision: UInt64
    var tracks: [Track]
    var collapsed: Set<String>
    var selectedLayer: String?
    var selectedTrack: String?
    var selectedLayers: Set<String> = []
    var disabledTracks: Set<String> = []
    var playhead: Double
    var seekGeneration = 0
    var duration: Double
    var audioOffset: Double
    var audio: TimelineAudioAnalysis?
    var palette: Palette
    var wave: Bool
    var spectrum: Bool
    var audioTrackHeights = TimelineAudioTrackHeights()
    var audioTrackLocale = Locale.current
    var waveformGain: Double
    var spectrumBrightness: Double
    var spectrumContrast: Double
    var snap: Bool
    var audioSnap: Bool
    var modelBoundaries: KoumoriBoundaries?
    var speech: SpeechTimeline?
    var speechFocus: UUID?
    var maximumModelSnap = 0.25
    var follow: Bool
    var step: Bool
    var isPlaying: Bool
    var classic: Bool
    var classicStart: Double?
    var playbackRange: TimelineRange? = nil
    var showsDragOffset = true
    var workspacePresentation: UUID?
    var workspaceViewport: TimelineViewportState?

    func isClipSelected(_ id: String) -> Bool {
        selectedLayer == id || selectedLayers.contains(id)
    }

    func isAudioTrackVisible(_ track: TimelineAudioTrack) -> Bool {
        switch track {
        case .spectrogram: spectrum
        case .waveform: wave
        }
    }

    func trimBoundary(for clip: Clip, edge: Drag.Edge) -> MediaTimestamp? {
        guard edge != .move, let clips = tracks.first(where: { $0.id == clip.trackID })?.clips,
              let index = clips.firstIndex(where: { $0.id == clip.id }) else { return nil }
        if edge == .start {
            return index > clips.startIndex ? clips[index - 1].endTime : nil
        }
        return index + 1 < clips.endIndex ? clips[index + 1].startTime : nil
    }

    struct Palette: Equatable {
        let wave: String
        let start: String
        let end: String
        let selected: String
        let inactive: String
        let low: String
        let middle: String
        let high: String
    }

    struct Track {
        let id: String
        let name: String
        let clips: [Clip]
    }

    struct Clip {
        let id: String
        let trackID: String
        let startTime: MediaTimestamp
        let endTime: MediaTimestamp
        let title: String
        let scene: SceneTimelineClip?

        var start: Double { startTime.seconds }
        var end: Double { endTime.seconds }
        var markers: [SceneTimelineMarker] { scene?.keyframes ?? [] }
    }

    struct Drag {
        enum Edge {
            case move, start, end
        }

        let clip: Clip
        let edge: Edge
        let time: Double
        var trackID: String
        var startTime: MediaTimestamp?
        var endTime: MediaTimestamp?
        var snapTarget: Double?
        var trimBoundary: MediaTimestamp?

        var start: Double { startTime?.seconds ?? (endTime?.seconds ?? clip.end) - (clip.end - clip.start) }
        var end: Double { endTime?.seconds ?? (startTime?.seconds ?? clip.start) + (clip.end - clip.start) }

        func overlaps(_ other: Clip) -> Bool {
            let roundingError = 2 * max(clip.start.ulp, clip.end.ulp, start.ulp, end.ulp)
            let startsBeforeEnd = startTime.map { $0.precedes(other.endTime) } ?? (other.end - start > roundingError)
            let endsAfterStart = endTime.map { other.startTime.precedes($0) } ?? (end - other.start > roundingError)
            return startsBeforeEnd && endsAfterStart
        }
    }
}
