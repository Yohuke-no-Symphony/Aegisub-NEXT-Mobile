import AVFoundation
import CoreVideo
import XCTest
@testable import AegiNextMobile

@MainActor
final class VideoBurnInTests: XCTestCase {
    func testBurnsVFRSourceWithH264AndAAC() async throws {
        let source = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let folder = FileManager.default.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: folder) }
        let destination = folder.appending(path: "export.mp4")
        let cue = SubtitleOverlayCue(start: 0, end: 2, text: "测试字幕 / 日本語", fontSize: 96)
        let compositor = SubtitleFrameCompositor(cues: [cue])

        try await SDRVideoBurner.export(source: source, to: destination, compositor: compositor,
                                        options: BurnInOptions(height: 144, quality: .small)) { _ in }

        let output = AVURLAsset(url: destination)
        let videoTracks = try await output.loadTracks(withMediaType: .video)
        let audioTracks = try await output.loadTracks(withMediaType: .audio)
        let video = try XCTUnwrap(videoTracks.first)
        let audio = try XCTUnwrap(audioTracks.first)
        let videoFormats = try await video.load(.formatDescriptions)
        let audioFormats = try await audio.load(.formatDescriptions)
        XCTAssertEqual(videoFormats.first.map(CMFormatDescriptionGetMediaSubType), kCMVideoCodecType_H264)
        XCTAssertEqual(audioFormats.first.map(CMFormatDescriptionGetMediaSubType), kAudioFormatMPEG4AAC)
        let dimensions = try await video.load(.naturalSize)
        XCTAssertEqual(dimensions.height, 144)
        let duration = try await output.load(.duration).seconds
        XCTAssertEqual(duration, 2, accuracy: 0.1)
        let sourceAsset = AVURLAsset(url: source)
        let sourceVideoTracks = try await sourceAsset.loadTracks(withMediaType: .video)
        let sourceAudioTracks = try await sourceAsset.loadTracks(withMediaType: .audio)
        let sourceVideo = try XCTUnwrap(sourceVideoTracks.first)
        let sourceAudio = try XCTUnwrap(sourceAudioTracks.first)
        let inputTimes = try sampleTimes(sourceAsset, track: sourceVideo)
        let outputTimes = try sampleTimes(output, track: video)
        XCTAssertEqual(inputTimes.count, 28, "The VFR fixture contains 28 displayed frames.")
        XCTAssertEqual(outputTimes.count, inputTimes.count)
        for (inputTime, outputTime) in zip(inputTimes, outputTimes) {
            XCTAssertEqual(outputTime, inputTime, accuracy: 0.002)
        }
        let sourceVideoStart = try await sourceVideo.load(.timeRange).start.seconds
        let sourceAudioStart = try await sourceAudio.load(.timeRange).start.seconds
        let outputVideoStart = try await video.load(.timeRange).start.seconds
        let outputAudioStart = try await audio.load(.timeRange).start.seconds
        XCTAssertEqual(outputAudioStart - outputVideoStart, sourceAudioStart - sourceVideoStart, accuracy: 0.025)
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: folder.path), ["export.mp4"])
    }

    func testOverlayIsTransparentOutsideCueAndUsesRichRuns() throws {
        let cue = SubtitleOverlayCue(start: 0.5, end: 1, text: "文字 + ✨", fontSize: 72,
                                     runs: [SubtitleOverlayRun(location: 0, length: 2, colorHex: "#A9E9D4")])
        let compositor = SubtitleFrameCompositor(cues: [cue])
        let size = CGSize(width: 640, height: 360)
        XCTAssertNil(compositor.makeOverlay(time: 0.2, size: size))
        let frame = try XCTUnwrap(compositor.makeOverlay(time: 0.75, size: size))
        XCTAssertEqual(frame.width, 640)
        XCTAssertNil(compositor.makeOverlay(time: 1, size: size))
    }

    private func sampleTimes(_ asset: AVAsset, track: AVAssetTrack) throws -> [Double] {
        let reader = try AVAssetReader(asset: asset)
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange
        ])
        guard reader.canAdd(output) else { throw MediaError.unableToRead }
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? MediaError.unableToRead }
        var times: [Double] = []
        while let sample = output.copyNextSampleBuffer() {
            guard sample.imageBuffer != nil else { continue }
            let attachments = CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false) as? [[String: Any]]
            if attachments?.first?[kCMSampleAttachmentKey_DoNotDisplay as String] as? Bool == true { continue }
            let time = sample.presentationTimeStamp
            times.append(try XCTUnwrap(time.isNumeric ? time.seconds : nil,
                                      "A displayed video frame must have a numeric timestamp."))
        }
        guard reader.status == .completed else { throw reader.error ?? MediaError.unableToRead }
        return times.sorted()
    }
}
