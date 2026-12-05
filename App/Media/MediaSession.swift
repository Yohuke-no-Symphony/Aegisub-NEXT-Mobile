import AVFoundation
import Foundation
import Observation

@MainActor
@Observable
final class MediaSession {
    let player = AVPlayer()
    private(set) var timeSeconds = 0.0
    private(set) var duration = 0.0
    private(set) var isPlaying = false
    private(set) var waveform: [Float] = []
    private(set) var frameRate = 30.0
    private(set) var sourceURL: URL?
    private(set) var isAudioOnly = false
    private(set) var exportProgress: Double?
    private(set) var lastError: String?

    private var scope: URL?
    private var visit = UUID()
    private var waveformTask: Task<[Float], Error>?
    private var exportTask: Task<Void, Error>?
    private var observer: Any?
    private var playbackObserver: NSKeyValueObservation?
    private let compositor = SubtitleFrameCompositor()

    init() {
        observer = player.addPeriodicTimeObserver(forInterval: CMTime(value: 1, timescale: 60), queue: .main) { [weak self] time in
            MainActor.assumeIsolated { self?.updateClock(time) }
        }
        playbackObserver = player.observe(\.timeControlStatus, options: [.new]) { [weak self] player, _ in
            let playing = player.timeControlStatus != .paused
            Task { @MainActor in self?.isPlaying = playing }
        }
    }

    isolated deinit {
        if let observer { player.removeTimeObserver(observer) }
        waveformTask?.cancel()
        exportTask?.cancel()
        scope?.stopAccessingSecurityScopedResource()
    }

    func open(url: URL) async throws {
        let opening = UUID()
        visit = opening
        let accessible = url.startAccessingSecurityScopedResource()
        var adopted = false
        defer { if accessible && !adopted { url.stopAccessingSecurityScopedResource() } }

        let asset = AVURLAsset(url: url)
        let tracks = try await asset.loadTracks(withMediaType: .video)
        let audioTracks = try await asset.loadTracks(withMediaType: .audio)
        let length = try await asset.load(.duration).seconds
        guard length.isFinite, length > 0, !tracks.isEmpty || !audioTracks.isEmpty else { throw MediaError.emptyMedia }
        let item = AVPlayerItem(asset: asset)
        var cadence = 30.0
        if let track = tracks.first {
            let nominal = Double(try await track.load(.nominalFrameRate))
            if nominal > 0 { cadence = nominal }
            item.videoComposition = try await compositor.composition(for: asset)
        }
        guard visit == opening else { throw CancellationError() }

        waveformTask?.cancel()
        player.pause()
        player.replaceCurrentItem(with: item)
        scope?.stopAccessingSecurityScopedResource()
        scope = accessible ? url : nil
        adopted = true
        sourceURL = url
        duration = length
        frameRate = cadence
        timeSeconds = 0
        isPlaying = false
        waveform = []
        isAudioOnly = tracks.isEmpty
        lastError = nil

        if !audioTracks.isEmpty {
            let bins = max(640, min(8192, Int(length * 20)))
            let task = Task.detached(priority: .utility) { try await WaveformReader.samples(from: url, binCount: bins) }
            waveformTask = task
            Task { [weak self] in
                guard let samples = try? await task.value, self?.visit == opening else { return }
                self?.waveform = samples
            }
        }
    }

    func close() {
        visit = UUID()
        waveformTask?.cancel()
        waveformTask = nil
        player.pause()
        player.replaceCurrentItem(with: nil)
        scope?.stopAccessingSecurityScopedResource()
        scope = nil
        sourceURL = nil
        duration = 0
        timeSeconds = 0
        waveform = []
        frameRate = 30
        isPlaying = false
        isAudioOnly = false
        lastError = nil
    }

    func updateSubtitles(_ cues: [SubtitleOverlayCue], provider: SubtitleFrameProvider?,
                         imageProvider: SubtitleImageProvider? = nil) {
        compositor.update(cues: cues, provider: provider, imageProvider: imageProvider)
        if !isPlaying, sourceURL != nil, !isAudioOnly {
            seek(to: timeSeconds)
        }
    }

    func togglePlay() {
        guard player.currentItem != nil else { return }
        if player.timeControlStatus != .paused {
            player.pause()
            isPlaying = false
        } else if timeSeconds >= duration - 0.035 {
            seek(to: 0)
            player.play()
            isPlaying = true
        } else {
            player.play()
            isPlaying = true
        }
    }

    func seek(to seconds: Double) {
        guard player.currentItem != nil, seconds.isFinite else { return }
        let target = min(duration, max(0, seconds))
        timeSeconds = target
        player.seek(to: CMTime(seconds: target, preferredTimescale: 60_000),
                    toleranceBefore: .zero, toleranceAfter: .zero)
    }

    func step(by count: Int) {
        guard let item = player.currentItem, count != 0 else { return }
        player.pause()
        isPlaying = false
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

    func export(to destination: URL, cues: [SubtitleOverlayCue], options: BurnInOptions,
                frameProvider: SubtitleFrameProvider? = nil,
                imageProvider: SubtitleImageProvider? = nil) async throws {
        guard exportTask == nil else { throw MediaError.exportInProgress }
        guard let sourceURL, !isAudioOnly else { throw MediaError.noVideo }
        let renderer = SubtitleFrameCompositor(cues: cues, provider: frameProvider, imageProvider: imageProvider,
                                               strictSharedRenderer: true)
        exportProgress = 0
        let task = Task.detached(priority: .userInitiated) { [weak self] in
            try await SDRVideoBurner.export(source: sourceURL, to: destination, compositor: renderer, options: options) { [weak self] progress in
                Task { @MainActor in
                    guard let self, self.exportTask != nil else { return }
                    self.exportProgress = progress
                }
            }
        }
        exportTask = task
        defer {
            exportTask = nil
            exportProgress = nil
        }
        try await withTaskCancellationHandler { try await task.value } onCancel: { task.cancel() }
    }

    func cancelExport() {
        exportTask?.cancel()
    }

    private func updateClock(_ time: CMTime) {
        guard time.seconds.isFinite else { return }
        timeSeconds = min(duration, max(0, time.seconds))
    }
}
