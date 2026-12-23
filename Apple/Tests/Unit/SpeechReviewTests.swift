import AVFoundation
import XCTest
@testable import AegiNextMobile

@MainActor
final class SpeechReviewTests: XCTestCase {
    func testPhoneTabsAndOldDockLayoutRevealAndPersistSpeech() throws {
        XCTAssertEqual(WorkbenchPanel.phonePanels, [.timeline, .subtitles, .styles, .effects, .more])
        let older = try XCTUnwrap(DockNode.standard.removing(.speechAnalysis))
        let group = try XCTUnwrap(older.groups.first(where: { older.group($0)?.panels.contains(.subtitles) == true }))
        let opened = older.revealingSpeechAnalysis()
        XCTAssertEqual(opened.group(group)?.labelPanel, .speechAnalysis)
        XCTAssertEqual(opened.revealingSpeechAnalysis(), opened)
        XCTAssertEqual(try JSONDecoder().decode(DockNode.self, from: JSONEncoder().encode(opened)), opened)
    }

    func testRoleConfirmationProtectsShortConflictingIndividualAndGeneratedCandidates() throws {
        let workspace = SpeechReviewWorkspace()
        let role = SpeechIdentity(id: UUID(), name: "甲", color: "#648ACB")
        let other = SpeechIdentity(id: UUID(), name: "乙", color: "#AA4466")
        let group = UUID().uuidString
        var segments = (0..<6).map { i in
            SpeechSegment(id: UUID().uuidString, start: Double(i), end: Double(i) + 1, score: 0.7, text: "发言",
                          speakerId: other.id.uuidString, speakerName: other.name, speakerColor: other.color,
                          reviewReason: "speaker_identity_uncertain", canReviewTogether: true, groupId: group)
        }
        segments[1].end = 1.1
        segments[1].tooShort = true
        segments[2].recognizedSpeakerId = other.id.uuidString
        segments[5].groupId = UUID().uuidString
        let rows = workspace.projectedRows(segments, mode: .speakers, offset: 0)
        XCTAssertEqual(rows.count, 6)
        rows[3].assign(other, individual: true)
        rows[4].generated = true
        let review = workspace.speakers
        review.load(rows, generation: UUID(), revision: 1)
        review.assignGroup(of: rows[0], to: role)
        XCTAssertEqual(rows.filter { $0.speaker == role }.map(\.id), [rows[0].id])
        XCTAssertTrue(rows[1].tooShort)
        XCTAssertTrue(rows[3].individual)
        review.filter = role.id
        XCTAssertEqual(review.filtered.map(\.id), [rows[0].id])
        XCTAssertEqual(review.timeline?.rows.map(\.id), [rows[0].id])
        rows[0].included = false
        review.assignGroup(of: rows[0], to: role)
        XCTAssertFalse(rows[0].included)
    }

    func testFillMatchesStableIdsWithoutRetimingOrPartialWrite() throws {
        let workspace = SpeechReviewWorkspace()
        let source = [SpeechSegment(id: UUID().uuidString, start: 2, end: 3, score: 1, text: ""),
                      SpeechSegment(id: UUID().uuidString, start: 5, end: 6, score: 1, text: "旧")]
        let rows = workspace.projectedRows(source, mode: .timing, offset: 1)
        var filled = source
        filled[0].start = 0
        filled[0].text = "你好"
        filled[1].text = "世界"
        XCTAssertThrowsError(try workspace.timing.mergeText([filled[0], filled[0]], into: rows))
        XCTAssertEqual(rows.map(\.text), ["", "旧"])
        try workspace.timing.mergeText(filled.reversed(), into: rows)
        XCTAssertEqual(rows.map(\.text), ["你好", "世界"])
        XCTAssertEqual(rows.first?.interval?.start.seconds, 1)
        XCTAssertEqual(rows.first?.audioSegment(offset: 1)?.start, 2)
    }

    func testOverlappingTimelineCandidatesUseDistinctLanesAndLongIntervalsRemainVisible() throws {
        let workspace = SpeechReviewWorkspace()
        let rows = workspace.projectedRows([
            SpeechSegment(id: UUID().uuidString, start: 0, end: 8, score: 1, text: ""),
            SpeechSegment(id: UUID().uuidString, start: 1, end: 3, score: 1, text: ""),
            SpeechSegment(id: UUID().uuidString, start: 3, end: 5, score: 1, text: "")
        ], mode: .speakers, offset: 0)
        let timeline = try XCTUnwrap(SpeechTimeline(rows))
        XCTAssertEqual(timeline.laneCount, 2)
        XCTAssertEqual(timeline.rows.map(\.lane), [0, 1, 1])
        XCTAssertEqual(timeline.visible(from: 5, to: 6).map(\.id), [rows[0].id])
    }

    func testAudioReuseSpeakerGenerationAndReopeningThroughNativeEngine() async throws {
        let url = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let root = URL.temporaryDirectory.appending(path: UUID().uuidString)
        let name = UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: name))
        let session = WorkbenchSession(directory: root, defaults: defaults)
        defer {
            session.media.close()
            try? FileManager.default.removeItem(at: root)
            defaults.removePersistentDomain(forName: name)
        }
        session.initialize(windowID: "speech")
        try await session.media.open(url: url)
        let trackID = try XCTUnwrap(session.media.selectedAudioTrackID)
        let workspace = session.media.koumori
        let input = try await workspace.audio(source: url, trackID: trackID) { _ in }
        let reused = try await workspace.audio(source: url, trackID: trackID) { _ in }
        XCTAssertTrue(input === reused)
        XCTAssertEqual(input.samples, Int64((session.media.duration * 16_000).rounded()), accuracy: 1)
        let role = UUID()
        let segments = [SpeechSegment(id: UUID().uuidString, start: 0, end: 1.5, score: 1, text: "台词",
                                      speakerId: role.uuidString, speakerName: "角色", speakerColor: "#2468AC")]
        let review = workspace.speech.speakers
        review.load(workspace.speech.projectedRows(segments, mode: .speakers, offset: 0),
                    generation: workspace.generation, revision: session.previewRevision)
        let before = session.snapshot?.tracks.count ?? 0
        try review.apply(session)
        XCTAssertEqual(session.snapshot?.tracks.count, before + 1)
        XCTAssertEqual(session.cue?.text, "台词")
        XCTAssertThrowsError(try review.apply(session))
        let reopened = try EngineSession().open(session.bytes())
        let track = try XCTUnwrap(reopened.tracks.first(where: { $0.speakerId == role }))
        XCTAssertEqual(track.cues.first?.text, "台词")
        XCTAssertEqual(track.cues.first?.speakerId, role)
        XCTAssertEqual(reopened.speakers, [SpeechIdentity(id: role, name: "角色", color: "#2468AC")])
        session.undo()
        XCTAssertEqual(session.snapshot?.tracks.count, before)
        XCTAssertFalse(review.isCurrent(session))
        session.media.close()
        XCTAssertTrue(review.candidates.isEmpty)
    }

    func testDiscardingSpeakerResultsCleansOnlyMatchingTemporaryExcerpts() throws {
        let root = URL.temporaryDirectory.appending(path: "aeginext-voices-\(UUID())", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: root) }
        let id = UUID()
        let wav = root.appending(path: id.uuidString.lowercased() + ".wav")
        try Data([42]).write(to: wav)
        var segment = SpeechSegment(id: UUID().uuidString, start: 1, end: 2, score: 0.9, text: "",
                                    speakerId: UUID().uuidString, isolatedAudioPath: wav.path)
        SpeechReview.removeExcerpts([segment])
        XCTAssertTrue(FileManager.default.fileExists(atPath: wav.path))
        segment.id = id.uuidString
        let workspace = SpeechReviewWorkspace()
        let review = workspace.speakers
        review.load(workspace.projectedRows([segment], mode: .speakers, offset: 0), generation: UUID(), revision: 1)
        let row = try XCTUnwrap(review.candidates.first)
        XCTAssertEqual(row.isolatedPath, wav.path)
        row.assign(SpeechIdentity(id: UUID(), name: "重分配", color: "#648ACB"), individual: true)
        XCTAssertNil(row.isolatedPath)
        workspace.reset()
        XCTAssertFalse(FileManager.default.fileExists(atPath: root.path))
    }

    func testSelectionCancellationPreservesReviewAndManualSpeakerGPUReportsAnError() async throws {
        let url = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let root = URL.temporaryDirectory.appending(path: UUID().uuidString)
        let name = UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: name))
        let session = WorkbenchSession(directory: root, defaults: defaults)
        defer {
            session.media.close()
            try? FileManager.default.removeItem(at: root)
            defaults.removePersistentDomain(forName: name)
        }
        session.initialize(windowID: name)
        try await session.media.open(url: url)
        let workspace = session.media.koumori
        let review = workspace.speech
        review.mode = .transcription
        review.useSelection = true
        let original = SpeechSegment(id: UUID().uuidString, start: 0, end: 1, score: 1, text: "保留")
        review.current.load(review.projectedRows([original], mode: .transcription, offset: 0),
                            generation: workspace.generation, revision: session.previewRevision)
        let saved = try session.bytes()
        review.analyze(session)
        XCTAssertNotNil(session.errorMessage)
        XCTAssertNil(review.taskID)
        session.errorMessage = nil
        session.setPlaybackRange(try XCTUnwrap(TimelineRange(0.15, 0.9)))
        review.analyze(session)
        let id = try XCTUnwrap(review.taskID)
        defer { MobileTaskCenter.shared.remove(id) }
        MobileTaskCenter.shared.cancel(id)
        let deadline = ContinuousClock.now + .seconds(5)
        while review.job?.state.isActive == true, ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTAssertEqual(review.job?.state, .cancelled)
        XCTAssertEqual(review.current.candidates.map(\.text), ["保留"])
        XCTAssertEqual(try session.bytes(), saved)
        let track = try XCTUnwrap(session.media.selectedAudioTrackID)
        let pcm = try await workspace.audio(source: url, trackID: track) { _ in }
        let command = SpeechRequest(action: "analyze", mode: "speakers", pcm: pcm.file.path,
                                    start: 0.15, end: 0.9, device: "gpu", library: session.libraryDirectory.path)
        do {
            _ = try await MobileSpeech.execute(command, root: root) { _ in }
            XCTFail("An explicit unsupported backend must not fall back to CPU")
        } catch let error as EngineError {
            XCTAssertTrue(error.message.localizedCaseInsensitiveContains("gpu"), error.message)
        }
    }

    func testBundledKoumoriJobKeepsRequestedCPUAndClearedResultsStayCleared() async throws {
        let url = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "SubtitleExport", withExtension: "mp4"))
        let root = URL.temporaryDirectory.appending(path: UUID().uuidString)
        let name = UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: name))
        let session = WorkbenchSession(directory: root, defaults: defaults)
        let preferences = UserDefaults.standard
        let device = preferences.object(forKey: "speech.koumori")
        let imported = preferences.object(forKey: "speech.imported")
        preferences.set("cpu", forKey: "speech.koumori")
        preferences.set(false, forKey: "speech.imported")
        defer {
            preferences.set(device, forKey: "speech.koumori")
            preferences.set(imported, forKey: "speech.imported")
            session.media.close()
            try? FileManager.default.removeItem(at: root)
            defaults.removePersistentDomain(forName: name)
        }
        session.initialize(windowID: "timing")
        try await session.media.open(url: url)
        let workspace = session.media.koumori
        workspace.speech.analyze(session)
        preferences.set("gpu", forKey: "speech.koumori")
        let deadline = ContinuousClock.now + .seconds(90)
        while workspace.job?.state.isActive == true, ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(100))
        }
        let job = try XCTUnwrap(workspace.job)
        defer { MobileTaskCenter.shared.remove(job.id) }
        XCTAssertEqual(job.state, .completed, job.detail ?? "")
        let prediction = try XCTUnwrap(workspace.prediction)
        XCTAssertEqual(prediction.requestedBackend, "cpu")
        XCTAssertEqual(prediction.backend, "cpu")
        XCTAssertNil(prediction.fallbackReason)
        XCTAssertEqual(prediction.sampleRate, 16_000)
        XCTAssertEqual(job.detail, "cpu → cpu")
        workspace.speech.loadTiming(session)
        XCTAssertEqual(workspace.speech.timing.candidates.count, prediction.segments.count)
        XCTAssertTrue(workspace.speech.timing.isCurrent(session))
        workspace.speech.timing.clear()
        workspace.speech.loadTiming(session)
        XCTAssertNil(workspace.speech.timing.revision)
    }
}
