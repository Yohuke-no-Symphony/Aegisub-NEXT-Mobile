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
    var duration: Double
    var audioOffset: Double
    var audio: TimelineAudioAnalysis?
    var palette: Palette
    var wave: Bool
    var spectrum: Bool
    var waveformGain: Double
    var spectrumBrightness: Double
    var spectrumContrast: Double
    var snap: Bool
    var audioSnap: Bool
    var modelBoundaries: KoumoriBoundaries?
    var maximumModelSnap = 0.25
    var follow: Bool
    var step: Bool
    var isPlaying: Bool
    var classic: Bool
    var classicStart: Double?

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
        let start: Double
        let end: Double
        let title: String
        let scene: SceneTimelineClip?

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
        var start: Double
        var end: Double
    }
}
