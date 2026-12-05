import AVFoundation

final class MediaSessionResources {
    let player = AVPlayer()
    let koumori: KoumoriWorkspace
    var analysisID: UUID?
    var playbackRequest: Task<Void, Never>?
    var timeObserver: Any?
    var finishObserver: NSObjectProtocol? {
        willSet {
            if let finishObserver { NotificationCenter.default.removeObserver(finishObserver) }
        }
    }

    @MainActor
    init() {
        koumori = KoumoriWorkspace()
    }

    deinit {
        if let timeObserver { player.removeTimeObserver(timeObserver) }
        if let finishObserver { NotificationCenter.default.removeObserver(finishObserver) }
        playbackRequest?.cancel()
        let analysisID = analysisID
        let koumori = koumori
        Task { @MainActor in
            if let analysisID { MobileTaskCenter.shared.cancel(analysisID) }
            koumori.reset()
            PlaybackAudioSession.shared.releaseIfUnowned()
        }
    }
}
