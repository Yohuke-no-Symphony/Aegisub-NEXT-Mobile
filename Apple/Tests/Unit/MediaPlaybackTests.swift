import AVFoundation
import XCTest
@testable import AegiNextMobile

@MainActor
final class MediaPlaybackTests: XCTestCase {
    func testKaraokeAuditionLoopsAndSeekCancelsPlayback() async throws {
        let source = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let session = MediaSession()
        defer { session.close() }
        try await session.open(url: source)
        session.auditionKaraoke(0.2..<0.6, loop: true)
        var previous = session.timeSeconds
        var wrapped = false
        for _ in 0..<160 {
            try await Task.sleep(for: .milliseconds(25))
            let current = session.timeSeconds
            if previous > 0.45 && current < 0.35 {
                wrapped = true
                break
            }
            previous = current
        }
        XCTAssertTrue(wrapped)
        XCTAssertTrue(session.isAuditioningKaraoke)
        session.seek(to: 1)
        XCTAssertFalse(session.isAuditioningKaraoke)
        XCTAssertFalse(session.isPlaying)
        XCTAssertFalse(try XCTUnwrap(session.player.currentItem).forwardPlaybackEndTime.isValid)
    }

    func testSelectedTransportResumesAndStopsAtRangeEnd() async throws {
        let source = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let session = MediaSession()
        defer { session.close() }
        try await session.open(url: source)
        let selection = try XCTUnwrap(TimelineRange(0.3, 0.9))
        session.seek(to: 0.55)
        session.toggleTransport(selection: selection, origin: 0, loop: false)
        XCTAssertEqual(session.timeSeconds, 0.55, accuracy: 0.01)
        for _ in 0..<120 {
            if !session.isTransportContinuing && session.timeSeconds >= 0.88 { break }
            try await Task.sleep(for: .milliseconds(25))
        }
        XCTAssertEqual(session.timeSeconds, 0.9, accuracy: 0.02)
        XCTAssertFalse(session.isTransportContinuing)
        session.toggleTransport(selection: selection, origin: 0, loop: true)
        XCTAssertEqual(session.timeSeconds, 0.3, accuracy: 0.02)
        var crossedMidpoint = false
        var wrapped = false
        for _ in 0..<120 {
            let time = session.timeSeconds
            if time >= 0.8 { crossedMidpoint = true }
            if crossedMidpoint, time < 0.5 {
                wrapped = true
                break
            }
            try await Task.sleep(for: .milliseconds(25))
        }
        XCTAssertTrue(wrapped)
        session.seekTransport(to: 1.2, selection: selection, origin: 0, loop: true)
        XCTAssertFalse(session.isTransportContinuing)
        XCTAssertEqual(session.timeSeconds, 1.2, accuracy: 0.02)
    }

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
