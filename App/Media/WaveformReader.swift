import AVFoundation
import Foundation

enum WaveformReader {
    @concurrent
    static func analyze(from url: URL, trackID: CMPersistentTrackID? = nil,
                        recipe: MobileAudioAnalysisRecipe = .init(), progress: (@Sendable (Double) -> Void)? = nil) async throws -> TimelineAudioAnalysis {
        var accumulator: TimelineAudioAccumulator?
        var lastProgress = 0.0
        let duration = try await decode(url: url, trackID: trackID, range: nil, prepare: { seconds in
            accumulator = try TimelineAudioAccumulator(recipe: recipe, durationHint: seconds)
            lastProgress = 0
        }) { start, limit, pcm in
            guard accumulator != nil else { return }
            try accumulator?.align(to: min(limit, start))
            let sampleCount = accumulator?.sampleCount ?? 0
            let offset = min(pcm.count, max(0, sampleCount - start))
            let end = offset + min(pcm.count - offset, max(0, limit - sampleCount))
            guard offset < end else { return }
            accumulator?.append(pcm[offset..<end])
            let completed = Double(accumulator?.sampleCount ?? 0) / Double(max(1, limit))
            if completed - lastProgress >= 0.01 {
                lastProgress = completed
                progress?(completed)
            }
        }
        var state = try accumulator ?? TimelineAudioAccumulator(recipe: recipe)
        accumulator = nil
        if state.sampleCount > 0 {
            try state.align(to: Int(ceil(duration * Double(TimelineAudioAnalysis.sampleRate))))
        }
        try Task.checkCancellation()
        let analysis = state.finish(duration: duration, url: url, trackID: trackID)
        progress?(1)
        return analysis
    }

    @concurrent
    static func detail(from url: URL, trackID: CMPersistentTrackID?, samples requested: Range<Int>,
                       spectrumRecipe: MobileAudioAnalysisRecipe? = nil) async throws -> TimelineAudioDetail {
        var samples = [Float](repeating: 0, count: requested.count)
        _ = try await decode(url: url, trackID: trackID, range: requested, prepare: { _ in
            samples = [Float](repeating: 0, count: requested.count)
        }) { start, limit, pcm in
            let first = max(start, requested.lowerBound)
            let last = min(start + pcm.count, limit, requested.upperBound)
            guard first < last else { return }
            samples.replaceSubrange((first - requested.lowerBound)..<(last - requested.lowerBound),
                                    with: pcm[(first - start)..<(last - start)])
        }
        var spectrum: TimelineAudioAnalysis?
        if let spectrumRecipe {
            var analysis = try TimelineAudioAccumulator(recipe: spectrumRecipe)
            let segmentLength = 8_192
            for start in stride(from: 0, to: samples.count, by: segmentLength) {
                try Task.checkCancellation()
                analysis.append(samples[start..<min(samples.count, start + segmentLength)])
            }
            spectrum = analysis.finish(duration: Double(samples.count) / Double(TimelineAudioAnalysis.sampleRate))
        }
        return TimelineAudioDetail(startSample: requested.lowerBound, samples: samples, spectrum: spectrum)
    }

    static func decode(url: URL, trackID: CMPersistentTrackID?, range: Range<Int>?,
                               sampleRate: Int = TimelineAudioAnalysis.sampleRate,
                               prepare: (Double) throws -> Void,
                               consume: (Int, Int, [Float]) throws -> Void) async throws -> Double {
        do {
            return try await decode(url: url, trackID: trackID, range: range, sampleRate: sampleRate, floatPCM: true,
                                    prepare: prepare, consume: consume)
        } catch {
            try Task.checkCancellation()
            guard error is MediaError || (error as NSError).domain == AVFoundationErrorDomain ||
                (error as NSError).domain == NSOSStatusErrorDomain else { throw error }
            return try await decode(url: url, trackID: trackID, range: range, sampleRate: sampleRate, floatPCM: false,
                                    prepare: prepare, consume: consume)
        }
    }

    private static func decode(url: URL, trackID: CMPersistentTrackID?, range: Range<Int>?, sampleRate: Int, floatPCM: Bool,
                               prepare: (Double) throws -> Void,
                               consume: (Int, Int, [Float]) throws -> Void) async throws -> Double {
        let hasScope = url.startAccessingSecurityScopedResource()
        defer { if hasScope { url.stopAccessingSecurityScopedResource() } }
        let asset = AVURLAsset(url: url)
        let duration = try await asset.load(.duration).seconds
        guard duration.isFinite, duration > 0 else { return 0 }
        let tracks = try await asset.loadTracks(withMediaType: .audio)
        let selected = trackID.map { id in tracks.first { $0.trackID == id } } ?? tracks.first
        guard let track = selected else {
            if trackID != nil { throw MediaError.unableToRead }
            return duration
        }

        try prepare(duration)
        let maxSample = Int(ceil(duration * Double(sampleRate)))
        let limit = min(maxSample, range?.upperBound ?? maxSample)
        let reader = try AVAssetReader(asset: asset)
        if let range {
            guard range.lowerBound < limit else { return duration }
            let scale = Int32(sampleRate)
            reader.timeRange = CMTimeRange(start: CMTime(value: Int64(range.lowerBound), timescale: scale),
                                           duration: CMTime(value: Int64(limit - range.lowerBound), timescale: scale))
        }
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            AVFormatIDKey: kAudioFormatLinearPCM,
            AVLinearPCMBitDepthKey: floatPCM ? 32 : 16,
            AVLinearPCMIsFloatKey: floatPCM,
            AVLinearPCMIsBigEndianKey: false,
            AVNumberOfChannelsKey: 1,
            AVSampleRateKey: sampleRate
        ])
        output.alwaysCopiesSampleData = false
        guard reader.canAdd(output) else { throw MediaError.unableToRead }
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? MediaError.unableToRead }
        defer { if reader.status == .reading { reader.cancelReading() } }

        var pcm = [Float]()
        var signedPCM = [Int16]()
        let sampleBytes = floatPCM ? MemoryLayout<Float>.size : MemoryLayout<Int16>.size
        while let sample = output.copyNextSampleBuffer() {
            try Task.checkCancellation()
            guard let block = sample.dataBuffer else { continue }
            let timestamp = sample.presentationTimeStamp.seconds
            guard timestamp.isFinite else { continue }
            let count = block.dataLength / sampleBytes
            guard count > 0 else { continue }
            if pcm.count != count {
                pcm = [Float](repeating: 0, count: count)
            }
            if floatPCM {
                try pcm.withUnsafeMutableBytes { try copy(block, to: $0) }
            } else {
                if signedPCM.count != count { signedPCM = [Int16](repeating: 0, count: count) }
                try signedPCM.withUnsafeMutableBytes { try copy(block, to: $0) }
                for index in signedPCM.indices { pcm[index] = Float(signedPCM[index]) / 32_768 }
            }
            let start = Int((timestamp * Double(sampleRate)).rounded())
            try consume(start, limit, pcm)
        }
        if reader.status == .failed { throw reader.error ?? MediaError.unableToRead }
        return duration
    }

    private static func copy(_ block: CMBlockBuffer, to bytes: UnsafeMutableRawBufferPointer) throws {
        guard let address = bytes.baseAddress,
              CMBlockBufferCopyDataBytes(block, atOffset: 0, dataLength: bytes.count, destination: address) == noErr else {
            throw MediaError.unableToRead
        }
    }
}
