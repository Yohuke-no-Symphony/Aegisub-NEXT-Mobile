import AVFoundation
import Foundation

enum WaveformReader {
    static func samples(from url: URL, binCount: Int) async throws -> [Float] {
        let hasScope = url.startAccessingSecurityScopedResource()
        defer { if hasScope { url.stopAccessingSecurityScopedResource() } }
        let asset = AVURLAsset(url: url)
        guard let track = try await asset.loadTracks(withMediaType: .audio).first else { return [] }
        let duration = try await asset.load(.duration).seconds
        guard duration.isFinite, duration > 0, binCount > 0 else { return [] }

        let sampleRate = 8_000.0
        let reader = try AVAssetReader(asset: asset)
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            AVFormatIDKey: kAudioFormatLinearPCM,
            AVLinearPCMBitDepthKey: 16,
            AVLinearPCMIsFloatKey: false,
            AVLinearPCMIsBigEndianKey: false,
            AVNumberOfChannelsKey: 1,
            AVSampleRateKey: sampleRate
        ])
        output.alwaysCopiesSampleData = false
        guard reader.canAdd(output) else { throw MediaError.unableToRead }
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? MediaError.unableToRead }
        defer { if reader.status == .reading { reader.cancelReading() } }

        var bins = Array(repeating: Float(0), count: binCount)
        while let sample = output.copyNextSampleBuffer() {
            try Task.checkCancellation()
            guard let block = sample.dataBuffer else { continue }
            let timestamp = sample.presentationTimeStamp.seconds
            guard timestamp.isFinite else { continue }
            var pcm = [Int16](repeating: 0, count: block.dataLength / MemoryLayout<Int16>.size)
            let status = pcm.withUnsafeMutableBytes { bytes in
                guard let address = bytes.baseAddress else { return kCMBlockBufferBadPointerParameterErr }
                return CMBlockBufferCopyDataBytes(block, atOffset: 0, dataLength: bytes.count, destination: address)
            }
            guard status == noErr else { continue }
            for (index, value) in pcm.enumerated() {
                let offset = timestamp + Double(index) / sampleRate
                guard offset >= 0, offset < duration else { continue }
                let bin = min(binCount - 1, Int(offset / duration * Double(binCount)))
                bins[bin] = max(bins[bin], Float(abs(Int(value))) / 32768)
            }
        }
        if reader.status == .failed { throw reader.error ?? MediaError.unableToRead }
        return bins
    }
}
