import AVFoundation

actor PlaybackAudioDriver {
    private let audio = AVAudioSession.sharedInstance()

    func activate() throws {
        try audio.setCategory(.playback, mode: .moviePlayback)
        do {
            try audio.setActive(true)
        } catch let error as NSError where error.domain == NSOSStatusErrorDomain &&
            error.code == AVAudioSession.ErrorCode.insufficientPriority.rawValue {
            try audio.setCategory(.playback, mode: .moviePlayback, options: .mixWithOthers)
            try audio.setActive(true)
        }
    }

    func deactivate() {
        try? audio.setActive(false, options: .notifyOthersOnDeactivation)
    }
}
