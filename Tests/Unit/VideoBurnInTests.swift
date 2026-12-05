import AVFoundation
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
}
