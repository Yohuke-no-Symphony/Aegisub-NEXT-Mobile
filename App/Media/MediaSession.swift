import AVFoundation
import Foundation
import Observation

@MainActor
@Observable
final class MediaSession {
    private let resources = MediaSessionResources()
    var player: AVPlayer { resources.player }
    var koumori: KoumoriWorkspace { resources.koumori }
    private(set) var timeSeconds = 0.0
    private(set) var duration = 0.0
    private(set) var isPlaying = false
    private(set) var audioAnalysis: TimelineAudioAnalysis?
    private(set) var frameRate = 30.0
    private(set) var sourceURL: URL?
    private(set) var isAudioOnly = false
    private(set) var hasAudio = false
    private(set) var audioStreamIndex: Int?
    private(set) var videoStreamIndex: Int?
    private(set) var lastError: String?

    private let identity = UUID()
    private var scope: ScopedFileAccess?
    private var opening = UUID()
    private(set) var streamOptions: [MediaStreamOption] = []
    private var visit = UUID()
    var analysisID: UUID? { resources.analysisID }
    private var playbackGeneration = UUID()
    private var karaokeAudition: Range<Double>?
    private var karaokeLoops = false
    var isAuditioningKaraoke: Bool { karaokeAudition != nil }
    private(set) var selectedAudioTrackID: CMPersistentTrackID?
    private(set) var selectedVideoTrackID: CMPersistentTrackID?
    private var playbackObserver: NSKeyValueObservation?
    private var itemObserver: NSKeyValueObservation?
    private let compositor = SubtitleFrameCompositor()

    init() {
        resources.timeObserver = player.addPeriodicTimeObserver(forInterval: CMTime(value: 1, timescale: 60), queue: .main) { [weak self] time in
            MainActor.assumeIsolated { self?.updateClock(time) }
        }
        playbackObserver = player.observe(\.timeControlStatus, options: [.new]) { [weak self] player, _ in
            let playing = player.timeControlStatus == .playing
            Task { @MainActor in self?.isPlaying = playing }
        }
    }

    func open(url: URL, videoIndex: Int? = nil, audioIndex: Int? = nil, useProjectSelection: Bool = false) async throws {
        let token = UUID()
        opening = token
        let prepared = try await prepareOpen(url: url, videoIndex: videoIndex, audioIndex: audioIndex,
                                             useProjectSelection: useProjectSelection)
        guard token == opening else { throw CancellationError() }
        adopt(prepared)
    }

    func inspectStreams(at url: URL) async throws -> [MediaStreamOption] {
        let access = ScopedFileAccess(url)
        defer { withExtendedLifetime(access) {} }
        let asset = AVURLAsset(url: url)
        guard try await asset.load(.isPlayable) else { throw MediaError.emptyMedia }
        let streams = await describe(try await asset.load(.tracks))
        guard !streams.isEmpty else { throw MediaError.emptyMedia }
        return streams
    }

    func prepareOpen(url: URL, videoIndex: Int? = nil, audioIndex: Int? = nil,
                     useProjectSelection: Bool = false) async throws -> PreparedMedia {
        let access = ScopedFileAccess(url)
        let asset = AVURLAsset(url: url)
        let (tracks, duration, playable) = try await asset.load(.tracks, .duration, .isPlayable)
        let selection = try MediaStreamSelection(tracks: tracks, videoIndex: videoIndex, audioIndex: audioIndex,
                                                  useProjectSelection: useProjectSelection)
        let length = duration.seconds
        guard playable, length.isFinite, length > 0, selection.video != nil || selection.audio != nil else {
            throw MediaError.emptyMedia
        }

        let playbackAsset = try await selection.playbackAsset(asset)
        let probeItem = AVPlayerItem(asset: playbackAsset)
        var cadence = 30.0
        if let track = selection.video {
            let nominal = Double(try await track.load(.nominalFrameRate))
            if nominal > 0 { cadence = nominal }
            probeItem.videoComposition = try await compositor.composition(for: playbackAsset)
        }

        let probe = AVPlayer(playerItem: probeItem)
        defer { probe.replaceCurrentItem(with: nil) }
        let clock = ContinuousClock()
        let deadline = clock.now.advanced(by: .seconds(12))
        while probeItem.status == .unknown, clock.now < deadline {
            try await Task.sleep(for: .milliseconds(25))
        }
        try Task.checkCancellation()
        guard probeItem.status == .readyToPlay else { throw probeItem.error ?? MediaError.unableToRead }
        let item = AVPlayerItem(asset: playbackAsset)
        item.videoComposition = probeItem.videoComposition
        return PreparedMedia(url: url, item: item, selection: selection, duration: length, frameRate: cadence,
                             access: access, streams: await describe(tracks))
    }

    func adopt(_ media: PreparedMedia) {
        koumori.reset()
        opening = UUID()
        visit = UUID()
        cancelAnalysis()
        pause()
        player.replaceCurrentItem(with: media.item)
        scope = media.access
        observe(media.item)
        sourceURL = media.url
        duration = media.duration
        frameRate = media.frameRate
        timeSeconds = 0
        audioAnalysis = nil
        streamOptions = media.streams
        isAudioOnly = media.selection.video == nil
        hasAudio = media.selection.audio != nil
        selectedAudioTrackID = media.selection.audio?.trackID
        selectedVideoTrackID = media.selection.video?.trackID
        audioStreamIndex = media.selection.audioIndex
        videoStreamIndex = media.selection.videoIndex
        lastError = nil
        configurePreview()
        analyzeAudio()
        if MobileSettings.shared.koumoriSnapEnabled { analyzeTiming() }
    }

    private func describe(_ tracks: [AVAssetTrack]) async -> [MediaStreamOption] {
        var streams: [MediaStreamOption] = []
        for (index, track) in tracks.enumerated() where track.mediaType == .video || track.mediaType == .audio {
            let language = try? await track.load(.extendedLanguageTag)
            streams.append(MediaStreamOption(id: index, isVideo: track.mediaType == .video, language: language))
        }
        return streams
    }

    func configurePreview() {
        let settings = MobileSettings.shared
        player.volume = Float(settings.volume)
        guard let item = player.currentItem else { return }
        item.preferredForwardBufferDuration = settings.previewBuffer
        guard let composition = item.videoComposition, composition.renderSize.height > 0 else { return }
        let scale = Float(min(1, Double(settings.previewRenderHeight) / composition.renderSize.height))
        guard abs(composition.renderScale - scale) > 0.001 else { return }
        let configuration = AVVideoComposition.Configuration(
            animationTool: composition.animationTool,
            colorPrimaries: composition.colorPrimaries,
            colorTransferFunction: composition.colorTransferFunction,
            colorYCbCrMatrix: composition.colorYCbCrMatrix,
            customVideoCompositorClass: composition.customVideoCompositorClass as? any AVVideoCompositing.Type,
            frameDuration: composition.frameDuration,
            instructions: composition.instructions,
            outputBufferDescription: composition.outputBufferDescription,
            perFrameHDRDisplayMetadataPolicy: composition.perFrameHDRDisplayMetadataPolicy,
            renderScale: scale,
            renderSize: composition.renderSize,
            sourceSampleDataTrackIDs: composition.sourceSampleDataTrackIDs,
            sourceTrackIDForFrameTiming: composition.sourceTrackIDForFrameTiming,
            spatialVideoConfigurations: composition.spatialVideoConfigurations
        )
        item.videoComposition = AVVideoComposition(configuration: configuration)
    }

    func analyzeAudio() {
        cancelAnalysis()
        guard let sourceURL, let trackID = selectedAudioTrackID else { return }
        audioAnalysis = nil
        let activeVisit = visit
        let recipe = MobileSettings.shared.audioAnalysisRecipe
        let resource = "\(identity)/\(activeVisit)/\(UUID())"
        resources.analysisID = MobileTaskCenter.shared.submit(kind: .audioAnalysis, resource: resource,
                                                   title: sourceURL.lastPathComponent) { [weak self] _, progress in
            let result = try await WaveformReader.analyze(from: sourceURL, trackID: trackID, recipe: recipe, progress: progress)
            try Task.checkCancellation()
            guard let self, self.visit == activeVisit else { throw CancellationError() }
            self.audioAnalysis = result
            progress(1)
            return nil
        }
    }

    private func cancelAnalysis() {
        if let analysisID { MobileTaskCenter.shared.cancel(analysisID) }
        resources.analysisID = nil
    }

    func close() {
        koumori.reset()
        opening = UUID()
        visit = UUID()
        cancelAnalysis()
        pause()
        itemObserver = nil
        resources.finishObserver = nil
        player.replaceCurrentItem(with: nil)
        scope = nil
        sourceURL = nil
        streamOptions = []
        duration = 0
        timeSeconds = 0
        audioAnalysis = nil
        frameRate = 30
        isAudioOnly = false
        hasAudio = false
        audioStreamIndex = nil
        videoStreamIndex = nil
        selectedAudioTrackID = nil
        selectedVideoTrackID = nil
        lastError = nil
    }

    func updateSubtitles(_ cues: [SubtitleOverlayCue], provider: SubtitleFrameProvider?,
                         imageProvider: SubtitleImageProvider? = nil) {
        compositor.update(cues: cues, provider: provider, imageProvider: imageProvider)
        if resources.playbackRequest == nil, player.currentItem?.forwardPlaybackEndTime.isValid != true,
           player.timeControlStatus == .paused, sourceURL != nil, !isAudioOnly {
            seek(to: timeSeconds)
        }
    }

    func togglePlay() {
        guard player.currentItem != nil else { return }
        if resources.playbackRequest != nil || player.timeControlStatus != .paused { pause() }
        else { play() }
    }

    func play() {
        guard player.currentItem != nil, resources.playbackRequest == nil else { return }
        let generation = UUID()
        playbackGeneration = generation
        lastError = nil
        resources.playbackRequest = Task { [weak self] in
            guard let self else { return }
            defer {
                if self.playbackGeneration == generation { self.resources.playbackRequest = nil }
            }
            do {
                try Task.checkCancellation()
                if hasAudio { try await PlaybackAudioSession.shared.acquire(self) }
                try Task.checkCancellation()
                configurePreview()
                player.isMuted = false
                if player.currentItem?.forwardPlaybackEndTime.isValid != true, timeSeconds >= duration - 0.035 {
                    seek(to: 0)
                }
                player.play()
            } catch is CancellationError {
            } catch {
                guard !Task.isCancelled else { return }
                let failure = error as NSError
                pause()
                lastError = "\(failure.localizedDescription) (\(failure.domain) \(failure.code))"
            }
        }
    }

    func pause(releaseAudio: Bool = true) {
        karaokeAudition = nil
        karaokeLoops = false
        playbackGeneration = UUID()
        resources.playbackRequest?.cancel()
        resources.playbackRequest = nil
        player.pause()
        isPlaying = false
        player.currentItem?.forwardPlaybackEndTime = .invalid
        if releaseAudio { PlaybackAudioSession.shared.release(self) }
    }

    func audition(from start: Double, to end: Double) {
        let lower = max(0, start)
        let upper = min(duration, end)
        guard lower < upper, let item = player.currentItem else { return }
        pause(releaseAudio: false)
        seek(to: lower)
        item.forwardPlaybackEndTime = CMTime(seconds: upper, preferredTimescale: 60_000)
        play()
    }

    func auditionKaraoke(_ range: Range<Double>, loop: Bool) {
        guard player.currentItem != nil, range.lowerBound >= 0, range.upperBound <= duration,
              !range.isEmpty else { return }
        audition(from: range.lowerBound, to: range.upperBound)
        karaokeAudition = range
        karaokeLoops = loop
    }

    func setKaraokeLooping(_ enabled: Bool) {
        karaokeLoops = isAuditioningKaraoke && enabled
    }

    func stopKaraokeAudition() {
        if isAuditioningKaraoke { pause() }
    }

    func seek(by seconds: Double) {
        seek(to: timeSeconds + seconds)
    }

    func seek(to seconds: Double) {
        guard let item = player.currentItem, seconds.isFinite else { return }
        if item.forwardPlaybackEndTime.isValid { pause() }
        let target = min(duration, max(0, seconds))
        timeSeconds = target
        player.seek(to: CMTime(seconds: target, preferredTimescale: 60_000),
                    toleranceBefore: .zero, toleranceAfter: .zero)
    }

    func step(by count: Int) {
        guard let item = player.currentItem, count != 0 else { return }
        pause()
        if !isAudioOnly, (count > 0 ? item.canStepForward : item.canStepBackward) {
            item.step(byCount: count)
            Task { [weak self, weak item] in
                try? await Task.sleep(for: .milliseconds(40))
                guard let self, let item, self.player.currentItem === item else { return }
                self.updateClock(item.currentTime())
            }
        } else {
            seek(to: timeSeconds + Double(count) / frameRate)
        }
    }

    private func observe(_ item: AVPlayerItem) {
        let observedVisit = visit
        itemObserver = item.observe(\.status, options: [.new]) { [weak self] item, _ in
            guard item.status == .failed else { return }
            let message = item.error?.localizedDescription ?? MediaError.unableToRead.localizedDescription
            Task { @MainActor in
                guard let self, self.visit == observedVisit else { return }
                self.lastError = message
                self.pause()
            }
        }
        resources.finishObserver = NotificationCenter.default.addObserver(forName: .AVPlayerItemDidPlayToEndTime, object: item, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, self.visit == observedVisit, self.resources.playbackRequest == nil else { return }
                if let range = self.karaokeAudition, self.karaokeLoops {
                    self.auditionKaraoke(range, loop: true)
                    return
                }
                self.pause()
            }
        }
    }

    private func updateClock(_ time: CMTime) {
        guard time.seconds.isFinite else { return }
        timeSeconds = min(duration, max(0, time.seconds))
    }
}
