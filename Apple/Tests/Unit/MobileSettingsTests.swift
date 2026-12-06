import XCTest
@testable import AegiNextMobile

@MainActor
final class MobileSettingsTests: XCTestCase {
    func testAudioTrackHeightsAreLocalAndSurviveSettingsImportAndReopen() async throws {
        let directory = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let fixture = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "DesktopSettingsV4", withExtension: "aegisettings"))
        let suite = "settings-tests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }

        let settings = MobileSettings(store: defaults, directory: directory)
        XCTAssertEqual(settings.audioTrackHeights, TimelineAudioTrackHeights(spectrogram: 68, waveform: 44))
        settings.setAudioTrackHeight(.waveform, to: 103)
        settings.setAudioTrackHeight(.spectrogram, to: 999)
        try await settings.importFrom(fixture)
        XCTAssertEqual(settings.audioTrackHeights, TimelineAudioTrackHeights(spectrogram: 240, waveform: 103))
        let exported = try await settings.exportData()
        XCTAssertEqual(exported, try Data(contentsOf: fixture))

        let reopened = MobileSettings(store: defaults, directory: directory)
        XCTAssertEqual(reopened.audioTrackHeights, settings.audioTrackHeights)
        reopened.setAudioTrackHeight(.waveform, to: 0)
        XCTAssertEqual(reopened.audioTrackHeights, TimelineAudioTrackHeights(spectrogram: 240, waveform: 32))
    }

    func testDesktopBundleRoundTripPreservesDesktopKeysAndAddsPortablePreset() async throws {
        let directory = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let fixture = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "DesktopSettingsV4", withExtension: "aegisettings"))
        let key = "settings-tests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: key))
        defer { defaults.removePersistentDomain(forName: key) }
        let settings = MobileSettings(store: defaults, directory: directory)
        try await settings.importFrom(fixture)
        XCTAssertEqual(settings.importedVersion, 4)
        let untouched = try await settings.exportData()
        XCTAssertEqual(untouched, try Data(contentsOf: fixture))

        settings.volume = 0.37
        settings.waveformGain = 2.5
        settings.spectrumBrightness = -1
        settings.spectrumContrast = 1.75
        settings.clipEndColor = "#EF445A"
        settings.timingPostProcessor.leadInMilliseconds = 160
        var recipe = settings.audioAnalysisRecipe
        recipe.fftSize = 2048
        recipe.window = .blackman
        settings.audioAnalysisRecipe = recipe
        try settings.setShortcut("CmdOrCtrl+Shift+K", for: .saveProject)
        XCTAssertThrowsError(try settings.setShortcut("CmdOrCtrl+Shift+K", for: .openProject))
        settings.save(MobileVideoPreset(id: UUID(), name: "Mobile SDR", height: 720, quality: .small))

        let destination = directory.appending(path: "RoundTrip.aegisettings")
        try await settings.exportData().write(to: destination)
        let original = try SettingsPackage.inspect(fixture)
        let current = try SettingsPackage.inspect(destination)
        XCTAssertEqual(current.version, 4)
        XCTAssertEqual(current.preferences["Volume"]?.numeric, 0.37)
        let display = current.preferences["AudioAnalysis"]?["Display"]
        XCTAssertEqual(display?["WaveformGain"]?.numeric, 2.5)
        XCTAssertEqual(display?["SpectrumBrightness"]?.numeric, 0.5)
        XCTAssertEqual(display?["SpectrumContrast"]?.numeric, 1.75)
        XCTAssertEqual(current.preferences["TimelineClips"]?["EndLine"]?.text, "#EF445A")
        XCTAssertEqual(current.preferences["TimingPostProcessor"]?["Options"]?["LeadInMilliseconds"]?.integer, 160)
        XCTAssertEqual(current.preferences["AudioAnalysis"]?["Recipe"]?["Window"]?.integer, 2)
        XCTAssertEqual(current.preferences["Koumori"], original.preferences["Koumori"])
        XCTAssertEqual(current.preferences["AudioCalibrations"], original.preferences["AudioCalibrations"])
        XCTAssertEqual(current.colorTags, original.colorTags)
        XCTAssertEqual(current.exportPresets["presets"]?.elements.first?["name"]?.text, "Mobile SDR")
        let reopened = MobileSettings(store: defaults, directory: directory)
        XCTAssertEqual(reopened.volume, settings.volume)
        XCTAssertEqual(reopened.waveformGain, 2.5)
        XCTAssertEqual(reopened.spectrumBrightness, -1)
        XCTAssertEqual(reopened.spectrumContrast, 1.75)
        XCTAssertEqual(reopened.shortcut(.saveProject), settings.shortcut(.saveProject))
    }

    func testRejectsCorruptPackageAndKeepsPreviouslyImportedSettings() async throws {
        let directory = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let fixture = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "DesktopSettingsV4", withExtension: "aegisettings"))
        let key = "settings-tests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: key))
        defer { defaults.removePersistentDomain(forName: key) }
        let settings = MobileSettings(store: defaults, directory: directory)
        try await settings.importFrom(fixture)
        settings.volume = 0.42
        let invalid = directory.appending(path: "invalid.aegisettings")
        try Data("Invalid ZIP".utf8).write(to: invalid)
        do {
            try await settings.importFrom(invalid)
            XCTFail("An invalid settings bundle was accepted")
        } catch {
            XCTAssertEqual(settings.importedVersion, 4)
            XCTAssertEqual(settings.volume, 0.42)
        }
    }
}
