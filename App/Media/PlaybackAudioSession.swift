import AVFoundation

@MainActor
final class PlaybackAudioSession {
    static let shared = PlaybackAudioSession()

    private weak var owner: MediaSession?
    private weak var interruptedOwner: MediaSession?
    private var transition: Task<Void, Error>?
    private var wantsActive = false
    private let driver = PlaybackAudioDriver()

    private init() {
        let audio = AVAudioSession.sharedInstance()
        let center = NotificationCenter.default
        center.addObserver(self, selector: #selector(interruption), name: AVAudioSession.interruptionNotification, object: audio)
        center.addObserver(self, selector: #selector(routeChanged), name: AVAudioSession.routeChangeNotification, object: audio)
        center.addObserver(self, selector: #selector(mediaServicesReset), name: AVAudioSession.mediaServicesWereResetNotification, object: audio)
    }

    func acquire(_ session: MediaSession) async throws {
        if let previous = owner, previous !== session { previous.pause(releaseAudio: false) }
        owner = session
        interruptedOwner = nil
        if !wantsActive { changeActivation(to: true) }
        do {
            try await transition?.value
            guard owner === session else { throw CancellationError() }
        } catch {
            if owner === session {
                owner = nil
                wantsActive = false
            }
            throw error
        }
    }

    func release(_ session: MediaSession) {
        if interruptedOwner === session { interruptedOwner = nil }
        guard owner === session else { return }
        owner = nil
        if wantsActive { changeActivation(to: false) }
    }

    func releaseIfUnowned() {
        if owner == nil && wantsActive { changeActivation(to: false) }
    }

    private func changeActivation(to requested: Bool) {
        wantsActive = requested
        let previous = transition
        let driver = driver
        transition = Task {
            _ = try? await previous?.value
            if requested {
                do {
                    try await driver.activate()
                } catch {
                    try await Task.sleep(for: .milliseconds(180))
                    try await driver.activate()
                }
            } else {
                await driver.deactivate()
            }
        }
    }

    @objc nonisolated private func interruption(_ notification: Notification) {
        guard let raw = notification.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt,
              let type = AVAudioSession.InterruptionType(rawValue: raw) else { return }
        let options = notification.userInfo?[AVAudioSessionInterruptionOptionKey] as? UInt ?? 0
        Task { @MainActor in
            switch type {
            case .began:
                interruptedOwner = owner
                owner?.pause(releaseAudio: false)
                owner = nil
                wantsActive = false
            case .ended:
                let previous = interruptedOwner
                interruptedOwner = nil
                if AVAudioSession.InterruptionOptions(rawValue: options).contains(.shouldResume) { previous?.play() }
            @unknown default: break
            }
        }
    }

    @objc nonisolated private func routeChanged(_ notification: Notification) {
        guard let raw = notification.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt,
              AVAudioSession.RouteChangeReason(rawValue: raw) == .oldDeviceUnavailable else { return }
        Task { @MainActor in owner?.pause() }
    }

    @objc nonisolated private func mediaServicesReset() {
        Task { @MainActor in
            owner?.pause()
            interruptedOwner = nil
        }
    }
}
