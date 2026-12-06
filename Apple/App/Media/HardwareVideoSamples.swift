import AVFoundation
import VideoToolbox

final class HardwareVideoSamples {
    private let session: VTCompressionSession
    private let source: AVAssetReaderOutput
    private var pending: [CMSampleBuffer] = []
    private var finished = false

    init(source: AVAssetReaderOutput, size: CGSize, bitrate: Int) throws {
        self.source = source
        var encoder: VTCompressionSession?
        let status = VTCompressionSessionCreate(allocator: nil, width: Int32(size.width), height: Int32(size.height),
            codecType: kCMVideoCodecType_H264, encoderSpecification: [
                kVTVideoEncoderSpecification_RequireHardwareAcceleratedVideoEncoder: true
            ] as CFDictionary, imageBufferAttributes: nil, compressedDataAllocator: nil,
            outputCallback: nil, refcon: nil, compressionSessionOut: &encoder)
        guard status == noErr, let encoder else { throw MediaError.hardwareEncoderUnavailable(status) }
        session = encoder
        let properties: [CFString: Any] = [
            kVTCompressionPropertyKey_AverageBitRate: bitrate,
            kVTCompressionPropertyKey_ProfileLevel: kVTProfileLevel_H264_High_AutoLevel,
            kVTCompressionPropertyKey_AllowFrameReordering: false,
            kVTCompressionPropertyKey_RealTime: false,
            kVTCompressionPropertyKey_ColorPrimaries: kCVImageBufferColorPrimaries_ITU_R_709_2,
            kVTCompressionPropertyKey_TransferFunction: kCVImageBufferTransferFunction_ITU_R_709_2,
            kVTCompressionPropertyKey_YCbCrMatrix: kCVImageBufferYCbCrMatrix_ITU_R_709_2
        ]
        try Self.check(VTSessionSetProperties(encoder, propertyDictionary: properties as CFDictionary))
        try Self.check(VTCompressionSessionPrepareToEncodeFrames(encoder))
    }

    deinit {
        VTCompressionSessionInvalidate(session)
    }

    func prepareFormatHint() throws -> CMFormatDescription? {
        try readBatch(limit: 1)
        return pending.last?.formatDescription
    }

    func nextSample() throws -> CMSampleBuffer? {
        if pending.isEmpty, !finished { try readBatch(limit: 8) }
        return pending.popLast()
    }

    private func readBatch(limit: Int) throws {
        let batch = CompressedFrameBatch()
        var submitted = 0
        while submitted < limit {
            try Task.checkCancellation()
            guard let sample = source.copyNextSampleBuffer() else {
                finished = true
                break
            }
            guard let image = sample.imageBuffer else {
                if sample.numSamples == 0 { continue }
                throw MediaError.unableToRead
            }
            try Self.check(VTCompressionSessionEncodeFrame(session, imageBuffer: image,
                presentationTimeStamp: sample.presentationTimeStamp, duration: sample.duration,
                frameProperties: nil, infoFlagsOut: nil) { status, flags, output in
                    batch.receive(status: status, flags: flags, sample: output)
                })
            submitted += 1
        }
        guard submitted > 0 else { return }
        try Self.check(VTCompressionSessionCompleteFrames(session, untilPresentationTimeStamp: .invalid))
        pending = try batch.framesForReading(expected: submitted)
    }

    private static func check(_ status: OSStatus) throws {
        if status != noErr { throw NSError(domain: NSOSStatusErrorDomain, code: Int(status)) }
    }
}

private final class CompressedFrameBatch: @unchecked Sendable {
    private let lock = NSLock()
    private var frames: [CMSampleBuffer] = []
    private var error: Error?

    func receive(status: OSStatus, flags: VTEncodeInfoFlags, sample: CMSampleBuffer?) {
        lock.withLock {
            if status != noErr {
                error = NSError(domain: NSOSStatusErrorDomain, code: Int(status))
            } else if let sample, !flags.contains(.frameDropped) {
                frames.append(sample)
            } else {
                error = MediaError.unableToWrite
            }
        }
    }

    func framesForReading(expected: Int) throws -> [CMSampleBuffer] {
        try lock.withLock {
            if let error { throw error }
            guard frames.count == expected else { throw MediaError.unableToWrite }
            return frames.sorted { $0.presentationTimeStamp > $1.presentationTimeStamp }
        }
    }
}
