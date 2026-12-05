import AVFoundation
import XCTest
@testable import AegiNextMobile

@MainActor
final class MediaPlaybackTests: XCTestCase {
    func testPlayerActivatesPlaybackAudioSessionAndAdvances() async throws {
        let source = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let session = MediaSession()
        defer { session.close() }
        try await session.open(url: source)
        session.play()
        for _ in 0..<160 {
            if session.lastError != nil || session.timeSeconds > 0.05 && session.isPlaying { break }
            try await Task.sleep(for: .milliseconds(25))
        }
        XCTAssertNil(session.lastError)
        XCTAssertEqual(AVAudioSession.sharedInstance().category, .playback)
        XCTAssertFalse(session.player.isMuted)
        XCTAssertGreaterThan(session.timeSeconds, 0.05)
        session.pause()
        XCTAssertFalse(session.isPlaying)
    }

    func testMediaUsesTheSameAudioTrackForPlaybackAndAnalysis() async throws {
        let source = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let session = MediaSession()
        defer { session.close() }
        try await session.open(url: source)
        XCTAssertTrue(session.hasAudio)
        XCTAssertFalse(session.isAudioOnly)
        XCTAssertNotNil(session.audioStreamIndex)
        XCTAssertNotNil(session.videoStreamIndex)
        let item = try XCTUnwrap(session.player.currentItem)
        let audio = try await item.asset.loadTracks(withMediaType: .audio)
        XCTAssertEqual(audio.count, 1)
        let job = try XCTUnwrap(session.analysisID)
        for _ in 0..<150 {
            if MobileTaskCenter.shared.entry(job)?.state.isActive == false { break }
            try await Task.sleep(for: .milliseconds(30))
        }
        let analysis = try XCTUnwrap(session.audioAnalysis, MobileTaskCenter.shared.entry(job)?.detail ?? "Audio analysis is incomplete")
        XCTAssertEqual(analysis.trackID, audio.first?.trackID)
        XCTAssertGreaterThanOrEqual(analysis.duration, 1.95)
        XCTAssertGreaterThan(try XCTUnwrap(analysis.peak(from: 0, to: 1)).maximum, 0.01)
    }
}
