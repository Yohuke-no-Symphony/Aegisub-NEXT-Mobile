import AVFoundation

struct MediaStreamSelection {
    let video: AVAssetTrack?
    let audio: AVAssetTrack?
    let videoIndex: Int?
    let audioIndex: Int?
    let requiresComposition: Bool

    init(tracks: [AVAssetTrack], videoIndex: Int?, audioIndex: Int?, useProjectSelection: Bool) throws {
        let videos = tracks.indices.filter { tracks[$0].mediaType == .video }
        let audios = tracks.indices.filter { tracks[$0].mediaType == .audio }
        func resolve(_ requested: Int?, within matches: [Int], type: AVMediaType) throws -> Int? {
            if let requested {
                guard matches.contains(requested) else {
                    throw MediaError.missingStream(type, requested)
                }
                return requested
            }
            return useProjectSelection ? nil : matches.first
        }
        self.videoIndex = try resolve(videoIndex, within: videos, type: .video)
        self.audioIndex = try resolve(audioIndex, within: audios, type: .audio)
        video = self.videoIndex.map { tracks[$0] }
        audio = self.audioIndex.map { tracks[$0] }
        requiresComposition = videos.count > 1 || audios.count > 1 ||
            (video == nil && !videos.isEmpty) || (audio == nil && !audios.isEmpty)
    }

    func playbackAsset(_ source: AVAsset, isolation: isolated (any Actor)? = #isolation) async throws -> AVAsset {
        guard requiresComposition else { return source }
        let composition = AVMutableComposition()
        for input in [video, audio].compactMap({ $0 }) {
            guard let target = composition.addMutableTrack(withMediaType: input.mediaType,
                                                           preferredTrackID: kCMPersistentTrackID_Invalid) else {
                throw MediaError.emptyMedia
            }
            let range = try await input.load(.timeRange)
            try target.insertTimeRange(range, of: input, at: range.start)
            if input.mediaType == .video { target.preferredTransform = try await input.load(.preferredTransform) }
        }
        let duration = try await source.load(.duration)
        if duration > composition.duration {
            composition.insertEmptyTimeRange(CMTimeRange(start: composition.duration, end: duration))
        }
        return composition
    }
}
