import UIKit
import XCTest
@testable import AegiNextMobile

final class TimelineEditingTests: XCTestCase {
    @MainActor
    func testKoumoriAppliesOverlappingIntervalsAsOneUndoAndRejectsAReplacedTrack() async throws {
        let root = URL.temporaryDirectory.appending(path: UUID().uuidString)
        let name = UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: name))
        let session = WorkbenchSession(directory: root, defaults: defaults)
        defer {
            session.media.close()
            try? FileManager.default.removeItem(at: root)
            defaults.removePersistentDomain(forName: name)
        }
        session.initialize(windowID: "koumori")
        let old = try XCTUnwrap(session.snapshot)
        let intervals = [KoumoriTimingInterval(start: .init(seconds: 0.5), end: .init(seconds: 2)),
                         KoumoriTimingInterval(start: .init(seconds: 1), end: .init(seconds: 3))]
        let generation = session.media.koumori.generation
        try session.applyKoumoriIntervals(intervals, generation: generation, revision: session.previewRevision)
        XCTAssertEqual(session.snapshot?.tracks.count, old.tracks.count + 2)
        let cues = try XCTUnwrap(session.snapshot).tracks.flatMap(\.cues)
        XCTAssertEqual(cues.count, 2)
        XCTAssertTrue(cues.allSatisfy { $0.text.isEmpty })
        session.undo()
        XCTAssertEqual(session.snapshot?.tracks.count, old.tracks.count)
        session.media.close()
        XCTAssertThrowsError(try session.applyKoumoriIntervals(intervals, generation: generation, revision: session.previewRevision))
    }

    func testContinuousZoomRetainsTheTimeBetweenTouchesAsTheCenterMoves() {
        var viewport = TimelineViewportState(scale: 62.5, horizontal: 3_200, vertical: 41)
        let anchor = viewport.time(at: 275)
        viewport.zoom(to: 108.36, anchoredAt: anchor, x: 302)
        XCTAssertEqual(viewport.scale, 108.36, accuracy: 0.000_01)
        XCTAssertEqual(viewport.time(at: 302), anchor, accuracy: 0.000_01)
        viewport.clamp(duration: 100, width: 820, contentHeight: 300, height: 380)
        XCTAssertEqual(viewport.vertical, 0)
        XCTAssertEqual(viewport.time(at: 302), anchor, accuracy: 0.000_01)
    }

    @MainActor
    func testPlaybackRangeTintPreservesClipAndLanePixels() throws {
        let view = TimelineViewportView()
        view.frame = CGRect(x: 0, y: 0, width: 320, height: 140)
        let tab = TimelineTabState()
        tab.viewport = TimelineViewportState(scale: 50)
        let clip = TimelineViewportContent.Clip(id: "clip", trackID: "track", startTime: .init(seconds: 1),
                                                endTime: .init(seconds: 2), title: "字幕", scene: nil)
        let palette = TimelineViewportContent.Palette(wave: "", start: "", end: "", selected: "", inactive: "#FF4455",
                                                     low: "", middle: "", high: "")
        var content = TimelineViewportContent(revision: 1, tracks: [.init(id: "track", name: "Track", clips: [clip])],
                                              collapsed: [], playhead: 0, duration: 10, audioOffset: 0, palette: palette,
                                              wave: false, spectrum: false, waveformGain: 1, spectrumBrightness: 1,
                                              spectrumContrast: 1, snap: false, audioSnap: false, follow: false,
                                              step: false, isPlaying: false, classic: false)
        let zoom = TimelineViewport.ZoomRequest()
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        let renderer = UIGraphicsImageRenderer(size: view.bounds.size, format: format)
        func render() throws -> CGImage {
            view.update(content, zoom: zoom, tabState: tab)
            return try XCTUnwrap(renderer.image { _ in view.draw(view.bounds) }.cgImage)
        }
        func pixel(_ image: CGImage, x: Int, y: Int) throws -> [UInt8] {
            let sample = try XCTUnwrap(image.cropping(to: CGRect(x: x, y: y, width: 1, height: 1)))
            let context = try XCTUnwrap(CGContext(data: nil, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4,
                                                  space: CGColorSpaceCreateDeviceRGB(),
                                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue |
                                                      CGBitmapInfo.byteOrder32Big.rawValue))
            context.draw(sample, in: CGRect(x: 0, y: 0, width: 1, height: 1))
            let bytes = try XCTUnwrap(context.data).assumingMemoryBound(to: UInt8.self)
            return Array(UnsafeBufferPointer(start: bytes, count: 4))
        }

        let unselected = try render()
        content.playbackRange = TimelineRange(0.5, 3.5)
        let selected = try render()
        let clipPixel = try pixel(selected, x: 132, y: 53)
        let lanePixel = try pixel(selected, x: 188, y: 53)
        XCTAssertEqual(clipPixel[3], 255)
        XCTAssertEqual(lanePixel[3], 255)
        XCTAssertNotEqual(clipPixel, lanePixel)
        XCTAssertNotEqual(clipPixel, try pixel(unselected, x: 132, y: 53))
        XCTAssertNotEqual(lanePixel, try pixel(unselected, x: 188, y: 53))
    }

    @MainActor
    func testAudioTrackGeometryFollowsSettingsVisibilityAndAccessibilityAdjustment() throws {
        let view = TimelineViewportView()
        view.frame = CGRect(x: 0, y: 0, width: 320, height: 225)
        let tab = TimelineTabState()
        let zoom = TimelineViewport.ZoomRequest()
        let palette = TimelineViewportContent.Palette(wave: "", start: "", end: "", selected: "", inactive: "",
                                                     low: "", middle: "", high: "")
        let tracks = (0..<6).map {
            TimelineViewportContent.Track(id: String($0), name: "Track \($0)", clips: [])
        }
        var content = TimelineViewportContent(revision: 1, tracks: tracks, collapsed: [], playhead: 0, duration: 30,
                                              audioOffset: 0, palette: palette, wave: true, spectrum: true,
                                              audioTrackHeights: .init(spectrogram: 85, waveform: 55), waveformGain: 1,
                                              spectrumBrightness: 1, spectrumContrast: 1, snap: true, audioSnap: false,
                                              follow: false, step: false, isPlaying: false, classic: false)
        func element(_ track: TimelineAudioTrack) -> UIAccessibilityElement? {
            _ = UIGraphicsImageRenderer(size: view.bounds.size).image { _ in view.draw(view.bounds) }
            return (view.accessibilityElements as? [UIAccessibilityElement])?.first {
                $0.accessibilityIdentifier == track.accessibilityID
            }
        }

        view.update(content, zoom: zoom, tabState: tab)
        let spectrum = try XCTUnwrap(element(.spectrogram))
        let waveform = try XCTUnwrap(element(.waveform))
        XCTAssertEqual(spectrum.accessibilityFrameInContainerSpace.height, 85)
        XCTAssertEqual(waveform.accessibilityFrameInContainerSpace.height, 55)
        XCTAssertEqual(waveform.accessibilityFrameInContainerSpace.minY, spectrum.accessibilityFrameInContainerSpace.maxY)
        var adjustedTrack: TimelineAudioTrack?
        var adjustedHeight: Int?
        view.onAudioTrackHeightChanged = { adjustedTrack = $0; adjustedHeight = $1 }
        waveform.accessibilityIncrement()
        XCTAssertEqual(adjustedTrack, .waveform)
        XCTAssertEqual(adjustedHeight, 56)
        XCTAssertEqual(element(.waveform)?.accessibilityFrameInContainerSpace.height, 56)

        content.audioTrackHeights[.waveform] = 56
        content.spectrum = false
        view.update(content, zoom: zoom, tabState: tab)
        XCTAssertNil(element(.spectrogram))
        XCTAssertEqual(element(.waveform)?.accessibilityFrameInContainerSpace.minY, spectrum.accessibilityFrameInContainerSpace.minY)
    }

    @MainActor
    func testPhoneTimelineReopensAtItsPreviousViewportUnlessSubtitleSelectionNeedsCentering() throws {
        let tabState = TimelineTabState()
        tabState.viewport = TimelineViewportState(scale: 60, horizontal: 800, vertical: 38)
        let clip = TimelineViewportContent.Clip(id: "selected", trackID: "5", startTime: .init(seconds: 30),
                                                endTime: .init(seconds: 34), title: "字幕", scene: nil)
        let rows = (0..<9).map { index in
            TimelineViewportContent.Track(id: String(index), name: "轨道 \(index)", clips: index == 5 ? [clip] : [])
        }
        let palette = TimelineViewportContent.Palette(wave: "", start: "", end: "", selected: "", inactive: "",
                                                     low: "", middle: "", high: "")
        let content = TimelineViewportContent(revision: 1, tracks: rows, collapsed: [], selectedLayer: clip.id,
                                              selectedTrack: clip.trackID, playhead: 65, seekGeneration: 2,
                                              duration: 100, audioOffset: 0, audio: nil, palette: palette,
                                              wave: false, spectrum: false, waveformGain: 1, spectrumBrightness: 1,
                                              spectrumContrast: 1, snap: true, audioSnap: false,
                                              follow: true, step: false, isPlaying: true, classic: false, classicStart: nil)

        func reopenTimeline() throws -> TimelineViewportState {
            let view = TimelineViewportView()
            view.update(content, zoom: .init(), tabState: tabState)
            view.frame = CGRect(x: 0, y: 0, width: 400, height: 165)
            view.layoutIfNeeded()
            return try XCTUnwrap(tabState.viewport)
        }

        let restored = try reopenTimeline()
        XCTAssertEqual(restored.scale, 60)
        XCTAssertEqual(restored.horizontal, 800)
        XCTAssertEqual(restored.vertical, 38)

        tabState.pendingSubtitleLayerID = clip.id
        let centered = try reopenTimeline()
        XCTAssertNil(tabState.pendingSubtitleLayerID)
        XCTAssertEqual(centered.scale, 60)
        XCTAssertEqual(centered.time(at: 168), 32, accuracy: 0.000_01)
        XCTAssertEqual(centered.vertical, 66)

        tabState.viewport = TimelineViewportState(scale: 60, horizontal: 600, vertical: 45)
        let reopenedWithoutNewSelection = try reopenTimeline()
        XCTAssertEqual(reopenedWithoutNewSelection.horizontal, 600)
        XCTAssertEqual(reopenedWithoutNewSelection.vertical, 45)
    }

    func testTimelineMoveAndPostProcessingUndoIndependently() throws {
        let session = try EngineSession()
        let initial = try session.apply(EngineCommand(kind: "appendTrack", name: "时间线"))
        let track = try XCTUnwrap(initial.tracks.last)
        let created = try session.apply(EngineCommand(kind: "appendCue", trackId: track.id, text: "片段",
                                                      start: MediaTimestamp(seconds: 2), end: MediaTimestamp(seconds: 3)))
        let cue = try XCTUnwrap(created.tracks.last?.cues.first)
        let moved = try session.apply(EngineCommand(kind: "updateLayerTiming", id: cue.layerId, trackId: track.id,
                                                    start: MediaTimestamp(seconds: 4), end: MediaTimestamp(seconds: 5),
                                                    isEnabled: true))
        XCTAssertEqual(moved.tracks.last?.cues.first?.start.seconds, 4)
        let finished = try session.apply(EngineCommand(kind: "applyTimingPostProcessor", id: cue.id,
                                                       parameters: ["leadInMilliseconds": .number(100),
                                                                    "leadOutMilliseconds": .number(350),
                                                                    "adjacencyEnabled": .boolean(false)]))
        let timed = try XCTUnwrap(finished.tracks.last?.cues.first)
        XCTAssertEqual(timed.start.seconds, 3.9, accuracy: 0.000_001)
        XCTAssertEqual(timed.end.seconds, 5.35, accuracy: 0.000_001)
        XCTAssertEqual(try session.apply(EngineCommand(kind: "undo")).tracks.last?.cues.first?.start.seconds, 4)
        XCTAssertEqual(try session.apply(EngineCommand(kind: "undo")).tracks.last?.cues.first?.start.seconds, 2)
    }

    func testWaveformKeepsSignedPeaksAndSpectrumPlacesToneInCorrectFrequencyRow() throws {
        var accumulator = try TimelineAudioAccumulator()
        let count = TimelineAudioAnalysis.sampleRate
        let tone: [Float] = (0..<count).map { Float(0.75 * sin(2 * .pi * 440 * Double($0) / Double(count))) }
        for start in stride(from: 0, to: count, by: 1_027) {
            accumulator.append(tone[start..<min(count, start + 1_027)])
        }
        let analysis = accumulator.finish(duration: 1)
        let peak = try XCTUnwrap(analysis.peak(from: 0.1, to: 0.2))
        XCTAssertLessThan(peak.minimum, -0.74)
        XCTAssertGreaterThan(peak.maximum, 0.74)

        let spectrum = analysis.spectrumColumns(for: 0.01)
        let rows = analysis.frequencyRows
        let column = spectrum.data[20 * rows..<21 * rows]
        let strongest = try XCTUnwrap(column.enumerated().max { $0.element < $1.element })
        let expected = Int(log(440.0 / 40) / log(8_000.0 / 40) * Double(rows))
        XCTAssertLessThanOrEqual(abs(strongest.offset - expected), 2)
        XCTAssertGreaterThan(strongest.element, 190)
    }

    func testLongMediaCompactsSpectrumAndWaveformWithoutDiscardingPeaks() throws {
        var recipe = MobileAudioAnalysisRecipe()
        recipe.spectrumSampleRate = 48_000
        recipe.fftSize = 512
        recipe.hopDivisor = 8
        recipe.frequencyBins = 512
        recipe.waveformBaseSamples = 128
        var accumulator = try TimelineAudioAccumulator(recipe: recipe, durationHint: 14_400)
        let count = TimelineAudioAnalysis.sampleRate
        let tone: [Float] = (0..<count).map { Float(0.9 * sin(2 * .pi * 440 * Double($0) / Double(count))) }
        accumulator.append(tone[...])
        let analysis = accumulator.finish(duration: 1)
        let small = analysis.spectrumColumns(for: analysis.finestColumnSeconds)
        XCTAssertGreaterThan(analysis.columnSeconds, analysis.finestColumnSeconds)
        XCTAssertLessThan(small.data.count, 20 * 512)
        XCTAssertTrue(small.data.contains(where: { $0 > 180 }))
        XCTAssertGreaterThan(analysis.peakSeconds, Double(recipe.waveformBaseSamples) / Double(count))
        let peak = try XCTUnwrap(analysis.peak(from: 0, to: 1))
        XCTAssertLessThan(peak.minimum, -0.89)
        XCTAssertGreaterThan(peak.maximum, 0.89)
    }
}
