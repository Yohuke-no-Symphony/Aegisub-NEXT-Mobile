import AVFoundation
import UIKit

final class MediaSessionResources {
    let player = AVPlayer()
    let koumori: KoumoriWorkspace
    var analysisID: UUID?
    var playbackRequest: Task<Void, Never>?
    var timeObserver: Any?
    private var memoryObserver: NSObjectProtocol?
    var finishObserver: NSObjectProtocol? {
        willSet {
            if let finishObserver { NotificationCenter.default.removeObserver(finishObserver) }
        }
    }

    @MainActor
    init() {
        koumori = KoumoriWorkspace()
        let workspace = koumori
        memoryObserver = NotificationCenter.default.addObserver(forName: UIApplication.didReceiveMemoryWarningNotification,
                                                                 object: nil, queue: .main) { [weak workspace] _ in
            Task { @MainActor in workspace?.releaseCachedAnalyzer() }
        }
    }

    deinit {
        if let timeObserver { player.removeTimeObserver(timeObserver) }
        if let finishObserver { NotificationCenter.default.removeObserver(finishObserver) }
        if let memoryObserver { NotificationCenter.default.removeObserver(memoryObserver) }
        playbackRequest?.cancel()
        let analysisID = analysisID
        let koumori = koumori
        Task { @MainActor in
            if let analysisID { MobileTaskCenter.shared.cancel(analysisID) }
            koumori.reset(releaseAnalyzer: true)
            PlaybackAudioSession.shared.releaseIfUnowned()
        }
    }
}
