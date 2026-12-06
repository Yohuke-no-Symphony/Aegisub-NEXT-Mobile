import AVFoundation

@MainActor
final class PreparedMedia {
    let url: URL
    let item: AVPlayerItem
    let videoConfiguration: AVVideoComposition.Configuration?
    let selection: MediaStreamSelection
    let duration: Double
    let frameRate: Double
    let access: ScopedFileAccess
    let streams: [MediaStreamOption]

    init(url: URL, item: AVPlayerItem, videoConfiguration: AVVideoComposition.Configuration?,
         selection: MediaStreamSelection, duration: Double,
         frameRate: Double, access: ScopedFileAccess, streams: [MediaStreamOption]) {
        self.url = url
        self.item = item
        self.videoConfiguration = videoConfiguration
        self.selection = selection
        self.duration = duration
        self.frameRate = frameRate
        self.access = access
        self.streams = streams
    }
}
