import AVFoundation
import Foundation

enum SDRVideoBurner {
    static func export(
        source: URL, to destination: URL, compositor: SubtitleFrameCompositor,
        options: BurnInOptions, videoTrackID: CMPersistentTrackID? = nil,
        audioTrackID: CMPersistentTrackID? = nil, useTrackSelection: Bool = false,
        progress: @escaping @Sendable (Double) -> Void
    ) async throws {
        let fileManager = FileManager.default
        guard !fileManager.fileExists(atPath: destination.path) else { throw MediaError.destinationExists }
        let temporary = destination.deletingLastPathComponent()
            .appending(path: ".aeginext-" + UUID().uuidString + ".mp4")
        defer { try? fileManager.removeItem(at: temporary) }
        let sourceScope = source.startAccessingSecurityScopedResource()
        defer { if sourceScope { source.stopAccessingSecurityScopedResource() } }

        let asset = AVURLAsset(url: source)
        let videos = try await asset.loadTracks(withMediaType: .video)
        guard let video = useTrackSelection ? videos.first(where: { $0.trackID == videoTrackID }) : videos.first else {
            throw MediaError.noVideo
        }
        let hdrTracks = try await asset.loadTracks(withMediaCharacteristic: .containsHDRVideo)
        guard !hdrTracks.contains(where: { $0.trackID == video.trackID }) else { throw MediaError.unsupportedHDR }
        let audios = try await asset.loadTracks(withMediaType: .audio)
        let audio = useTrackSelection ? audios.first(where: { $0.trackID == audioTrackID }) : audios.first
        if useTrackSelection, !options.muteAudio, audioTrackID != nil, audio == nil {
            throw MediaError.unableToRead
        }
        let duration = try await asset.load(.duration)
        let renderAsset: AVAsset
        if videos.count > 1 {
            let isolated = AVMutableComposition()
            guard let track = isolated.addMutableTrack(withMediaType: .video, preferredTrackID: video.trackID) else {
                throw MediaError.noVideo
            }
            let range = try await video.load(.timeRange)
            try track.insertTimeRange(range, of: video, at: range.start)
            track.preferredTransform = try await video.load(.preferredTransform)
            renderAsset = isolated
        } else {
            renderAsset = asset
        }
        let composition = try await compositor.composition(for: renderAsset)
        let resolution = dimensions(composition.renderSize, height: options.height)

        let reader = try AVAssetReader(asset: asset)
        let videoOutput = AVAssetReaderVideoCompositionOutput(videoTracks: [video], videoSettings: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange
        ])
        videoOutput.videoComposition = composition
        videoOutput.alwaysCopiesSampleData = false
        guard reader.canAdd(videoOutput) else { throw MediaError.unableToRead }
        reader.add(videoOutput)

        let writer = try AVAssetWriter(outputURL: temporary, fileType: .mp4)
        writer.shouldOptimizeForNetworkUse = true
        let bitrate = try options.targetVideoBitrate(for: resolution)
        var audioChannel: MediaChannel?
        if let audio, !options.muteAudio {
            let format = try await audio.load(.formatDescriptions).first
            let originalChannels = format?.audioStreamBasicDescription?.mChannelsPerFrame ?? 2
            let channelCount = max(1, min(2, Int(originalChannels)))
            let audioOutput = AVAssetReaderTrackOutput(track: audio, outputSettings: [
                AVFormatIDKey: kAudioFormatLinearPCM,
                AVLinearPCMBitDepthKey: 16,
                AVLinearPCMIsFloatKey: false,
                AVNumberOfChannelsKey: channelCount,
                AVSampleRateKey: 48_000
            ])
            let audioInput = AVAssetWriterInput(mediaType: .audio, outputSettings: [
                AVFormatIDKey: kAudioFormatMPEG4AAC,
                AVSampleRateKey: 48_000,
                AVNumberOfChannelsKey: channelCount,
                AVEncoderBitRateKey: min(channelCount == 1 ? 160_000 : 320_000, options.audioBitrate ?? (channelCount == 1 ? 96_000 : 160_000))
            ])
            guard reader.canAdd(audioOutput) else { throw MediaError.unableToRead }
            reader.add(audioOutput)
            audioChannel = MediaChannel(input: audioInput, video: false, nextSample: audioOutput.copyNextSampleBuffer)
        }

        do {
            guard reader.startReading() else { throw reader.error ?? MediaError.unableToRead }
            let videoChannel = try makeVideoChannel(output: videoOutput, reader: reader, size: resolution,
                                                    bitrate: bitrate, encoder: options.encoder ?? .automatic)
            var channels = [videoChannel]
            if let audioChannel { channels.append(audioChannel) }
            for channel in channels {
                guard writer.canAdd(channel.input) else { throw MediaError.unableToWrite }
                writer.add(channel.input)
            }
            guard writer.startWriting() else { throw writer.error ?? MediaError.unableToWrite }
            writer.startSession(atSourceTime: .zero)
            try await transfer(channels: channels, reader: reader, writer: writer,
                               duration: duration.seconds, progress: progress)
            try Task.checkCancellation()
            if duration.isNumeric, duration > .zero { writer.endSession(atSourceTime: duration) }
            await writer.finishWriting()
            try Task.checkCancellation()
            guard writer.status == .completed else { throw writer.error ?? MediaError.unableToWrite }
            try fileManager.moveItem(at: temporary, to: destination)
            progress(1)
        } catch {
            if reader.status == .reading { reader.cancelReading() }
            if writer.status == .writing { writer.cancelWriting() }
            throw error
        }
    }

    private static func makeVideoChannel(output: AVAssetReaderOutput, reader: AVAssetReader, size: CGSize,
                                         bitrate: Int, encoder: BurnInEncoder) throws -> MediaChannel {
        if encoder == .hardware {
            let samples = try HardwareVideoSamples(source: output, size: size, bitrate: bitrate)
            guard let format = try samples.prepareFormatHint() else { throw reader.error ?? MediaError.unableToRead }
            let input = AVAssetWriterInput(mediaType: .video, outputSettings: nil, sourceFormatHint: format)
            return MediaChannel(input: input, video: true, nextSample: samples.nextSample)
        }
        let input = AVAssetWriterInput(mediaType: .video, outputSettings: [
            AVVideoCodecKey: AVVideoCodecType.h264,
            AVVideoWidthKey: Int(size.width),
            AVVideoHeightKey: Int(size.height),
            AVVideoScalingModeKey: AVVideoScalingModeResizeAspect,
            AVVideoColorPropertiesKey: [
                AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
                AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
                AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2
            ],
            AVVideoCompressionPropertiesKey: [
                AVVideoAverageBitRateKey: bitrate,
                AVVideoProfileLevelKey: AVVideoProfileLevelH264HighAutoLevel
            ]
        ])
        return MediaChannel(input: input, video: true, nextSample: output.copyNextSampleBuffer)
    }

    static func dimensions(_ source: CGSize, height: Int?) -> CGSize {
        let limit = Double(max(2, height ?? Int(source.height.rounded())))
        let ratio = min(1, limit / max(1, source.height))
        let width = max(2, floor(source.width * ratio / 2) * 2)
        let outputHeight = max(2, floor(source.height * ratio / 2) * 2)
        return CGSize(width: width, height: outputHeight)
    }

    private static func transfer(
        channels: [MediaChannel], reader: AVAssetReader, writer: AVAssetWriter, duration: Double,
        progress: @Sendable (Double) -> Void
    ) async throws {
        var pending = channels
        var lastProgress = -1.0
        while !pending.isEmpty {
            try Task.checkCancellation()
            guard writer.status == .writing else { throw writer.error ?? MediaError.unableToWrite }
            if reader.status == .failed { throw reader.error ?? MediaError.unableToRead }
            let advanced = try autoreleasepool {
                var advanced = false
                for index in pending.indices.reversed() {
                    let channel = pending[index]
                    guard channel.input.isReadyForMoreMediaData else { continue }
                    advanced = true
                    guard let sample = try channel.nextSample() else {
                        if reader.status == .failed { throw reader.error ?? MediaError.unableToRead }
                        channel.input.markAsFinished()
                        pending.remove(at: index)
                        continue
                    }
                    guard channel.input.append(sample) else { throw writer.error ?? MediaError.unableToWrite }
                    if channel.video, duration.isFinite, duration > 0 {
                        let current = max(0, min(0.99, sample.presentationTimeStamp.seconds / duration))
                        if current - lastProgress >= 0.01 {
                            lastProgress = current
                            progress(current)
                        }
                    }
                }
                return advanced
            }
            if !advanced { try await Task.sleep(for: .milliseconds(3)) }
        }
    }
}

private struct MediaChannel {
    let input: AVAssetWriterInput
    let video: Bool
    let nextSample: () throws -> CMSampleBuffer?
}
