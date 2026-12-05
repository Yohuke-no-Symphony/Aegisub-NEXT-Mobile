import AVFoundation
import Foundation

struct TimelineVideoTimingIndex: Encodable, Sendable {
    let frameTimes: [MediaTimestamp]
    let keyframes: [Int]

    @concurrent
    static func read(_ url: URL, trackID: CMPersistentTrackID? = nil, origin: MediaTimestamp?) async throws -> Self {
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        let asset = AVURLAsset(url: url)
        let tracks = try await asset.loadTracks(withMediaType: .video)
        guard let track = trackID.flatMap({ id in tracks.first { $0.trackID == id } }) ?? tracks.first else {
            throw TimingError.noVideo
        }
        let reader = try AVAssetReader(asset: asset)
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: nil)
        output.alwaysCopiesSampleData = false
        guard reader.canAdd(output) else { throw MediaError.unableToRead }
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? MediaError.unableToRead }
        defer { if reader.status == .reading { reader.cancelReading() } }

        let offset: CMTime
        if let origin, let scale = Int32(exactly: origin.denominator), scale > 0 {
            offset = CMTime(value: origin.numerator, timescale: scale)
        } else {
            offset = CMTime(seconds: origin?.seconds ?? 0, preferredTimescale: 1_000_000)
        }
        var frames: [(time: CMTime, isKeyframe: Bool)] = []
        while let sample = output.copyNextSampleBuffer() {
            try Task.checkCancellation()
            let attachments = CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false) as? [[String: Any]]
            for index in 0..<sample.numSamples {
                var timing = CMSampleTimingInfo()
                guard CMSampleBufferGetSampleTimingInfo(sample, at: index, timingInfoOut: &timing) == noErr else {
                    throw MediaError.unableToRead
                }
                let time = CMTimeSubtract(timing.presentationTimeStamp, offset)
                guard time.isNumeric, time.timescale > 0 else { continue }
                let metadata = attachments.flatMap { $0.indices.contains(index) ? $0[index] : nil }
                let isKeyframe = metadata?[kCMSampleAttachmentKey_NotSync as String] as? Bool != true
                frames.append((time, isKeyframe))
            }
            if frames.count > 2_000_000 { throw TimingError.frameLimit }
        }
        if reader.status == .failed { throw reader.error ?? MediaError.unableToRead }
        frames.sort { CMTimeCompare($0.time, $1.time) < 0 }
        var times: [MediaTimestamp] = []
        var keyframes: [Int] = []
        var previous: CMTime?
        for frame in frames {
            if previous.map({ CMTimeCompare($0, frame.time) != 0 }) ?? true {
                times.append(MediaTimestamp(numerator: frame.time.value, denominator: Int64(frame.time.timescale)))
                previous = frame.time
            }
            if frame.isKeyframe, keyframes.last != times.count - 1 {
                keyframes.append(times.count - 1)
            }
        }
        guard !times.isEmpty, !keyframes.isEmpty else { throw TimingError.noKeyframes }
        return Self(frameTimes: times, keyframes: keyframes)
    }

    enum TimingError: LocalizedError {
        case noVideo, noKeyframes, frameLimit

        var errorDescription: String? {
            switch self {
            case .noVideo: "当前工程没有可读取的视频轨道。"
            case .noKeyframes: "视频没有可用的关键帧时间。"
            case .frameLimit: "视频帧数超过计时索引支持的上限。"
            }
        }
    }
}
