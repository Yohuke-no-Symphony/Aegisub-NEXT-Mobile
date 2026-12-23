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
        let fresh = directory.appending(path: "Fresh.aegisettings")
        try await settings.exportData().write(to: fresh)
        XCTAssertEqual(try SettingsPackage.inspect(fresh).preferences["Koumori"]?["Enabled"]?.boolean, true)
        settings.setAudioTrackHeight(.waveform, to: 103)
        settings.setAudioTrackHeight(.spectrogram, to: 999)
        try await settings.importFrom(fixture)
        XCTAssertEqual(settings.audioTrackHeights, TimelineAudioTrackHeights(spectrogram: 240, waveform: 103))
        let exported = try await settings.exportData()
        let portable = directory.appending(path: "Portable.aegisettings")
        try exported.write(to: portable)
        XCTAssertEqual(try SettingsPackage.inspect(portable).version, 6)

        let reopened = MobileSettings(store: defaults, directory: directory)
        XCTAssertEqual(reopened.audioTrackHeights, settings.audioTrackHeights)
        reopened.setAudioTrackHeight(.waveform, to: 0)
        XCTAssertEqual(reopened.audioTrackHeights, TimelineAudioTrackHeights(spectrogram: 240, waveform: 32))
    }

    func testEditingDesktopPresetRetainsPortableSettingsAndLocalHeight() throws {
        let directory = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        defer { try? FileManager.default.removeItem(at: directory) }
        let suite = "settings-tests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let id = UUID()
        let original: SettingsJSON = .object([
            "codec": .string("H264"), "container": .string("MP4"), "encodingMode": .string("SOFTWARE"),
            "rateControlMode": .string("CRF"), "quality": .number(16), "videoBitrate": .number(4_800_000),
            "audioMode": .string("Copy"), "audioBitrate": .number(192_000), "preset": .string("slow")
        ])
        let row: SettingsJSON = .object(["id": .string(id.uuidString), "name": .string("Source"), "settings": original])
        let archive: SettingsJSON = .object(["version": .number(3), "presets": .array([row])])
        let request = LibraryVideoRequest(directory: directory.appending(path: "AegiNext/EffectLibrary").path,
                                          action: "upsert", exportPresets: archive, id: nil)
        _ = try EngineSession().query(request, as: LibraryVideoResponse.self)
        let settings = MobileSettings(store: defaults, directory: directory)
        try settings.refreshVideoPresets()
        var edited = try XCTUnwrap(settings.videoPresets.first)
        edited.name = "Renamed"
        edited.height = 720
        try settings.save(edited)
        let reopened = MobileSettings(store: defaults, directory: directory)
        try reopened.refreshVideoPresets()
        XCTAssertEqual(reopened.libraryVideoRows.first?.settings, original)
        XCTAssertEqual(reopened.videoPresets, [edited])
        edited.muteAudio = true
        try reopened.save(edited)
        XCTAssertEqual(reopened.libraryVideoRows.first?.settings, original.replacing(["audioMode"][...], with: .string("None")))
    }

    func testFailedPresetMigrationDoesNotReplaceExistingSettingsFile() async throws {
        let source = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "DesktopSettingsV4", withExtension: "aegisettings"))
        let destination = URL.temporaryDirectory.appending(path: UUID().uuidString + ".aegisettings")
        defer { try? FileManager.default.removeItem(at: destination) }
        let previous = Data("previous settings".utf8)
        try previous.write(to: destination)
        do {
            _ = try await SettingsPackage.importFile(source, to: destination) { _ in throw CocoaError(.fileWriteOutOfSpace) }
            XCTFail("A failed migration must abort installation")
        } catch let error as CocoaError {
            XCTAssertEqual(error.code, .fileWriteOutOfSpace)
        }
        XCTAssertEqual(try Data(contentsOf: destination), previous)
    }

    func testLocalExportPresetMigratesOnceAndTracksResourceLibraryChanges() async throws {
        let directory = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let suite = "settings-tests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let legacy = MobileVideoPreset(id: UUID(), name: "Mobile", height: 540, quality: .high)
        defaults.set(try JSONEncoder().encode([legacy]), forKey: "settings.local-video-presets")
        let settings = MobileSettings(store: defaults, directory: directory)
        try settings.refreshVideoPresets()
        try settings.refreshVideoPresets()
        XCTAssertEqual(settings.videoPresets, [legacy])
        let library = EffectLibrarySession(directory: directory.appending(path: "AegiNext/EffectLibrary"))
        let snapshot = try await library.read()
        XCTAssertEqual(snapshot.exportPresets?.map(\.name), ["Mobile"])
        var changed = legacy
        changed.name = "Archive"
        try settings.save(changed)
        let reopened = MobileSettings(store: defaults, directory: directory)
        try reopened.refreshVideoPresets()
        XCTAssertEqual(reopened.videoPresets, [changed])
        try reopened.removeVideoPreset(changed.id)
        try settings.refreshVideoPresets()
        XCTAssertTrue(settings.videoPresets.isEmpty)
    }

    func testDesktopBundleRoundTripPreservesDesktopKeysAndKeepsPresetsInLibrary() async throws {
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
        let portable = directory.appending(path: "Portable.aegisettings")
        try untouched.write(to: portable)
        XCTAssertEqual(try SettingsPackage.inspect(portable).version, 6)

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
        try settings.save(MobileVideoPreset(id: UUID(), name: "Mobile SDR", height: 720, quality: .small))

        let destination = directory.appending(path: "RoundTrip.aegisettings")
        try await settings.exportData().write(to: destination)
        let original = try SettingsPackage.inspect(fixture)
        let current = try SettingsPackage.inspect(destination)
        XCTAssertEqual(current.version, 6)
        XCTAssertEqual(current.preferences["Volume"]?.numeric, 0.37)
        let display = current.preferences["AudioAnalysis"]?["Display"]
        XCTAssertEqual(display?["WaveformGain"]?.numeric, 2.5)
        XCTAssertEqual(display?["SpectrumBrightness"]?.numeric, 0.5)
        XCTAssertEqual(display?["SpectrumContrast"]?.numeric, 1.75)
        XCTAssertEqual(current.preferences["TimelineClips"]?["EndLine"]?.text, "#EF445A")
        XCTAssertEqual(current.preferences["TimingPostProcessor"]?["Options"]?["LeadInMilliseconds"]?.integer, 160)
        XCTAssertEqual(current.preferences["AudioAnalysis"]?["Recipe"]?["Window"]?.integer, 2)
        XCTAssertEqual(current.preferences["Koumori"]?["Enabled"], original.preferences["Koumori"]?["Enabled"])
        XCTAssertNil(current.preferences["Koumori"]?["SnapEnabled"])
        XCTAssertEqual(current.preferences["AudioCalibrations"], original.preferences["AudioCalibrations"])
        XCTAssertEqual(current.colorTags, original.colorTags)
        XCTAssertTrue(current.exportPresets["presets"]?.elements.isEmpty == true)
        try await settings.importFrom(destination)
        XCTAssertEqual(settings.videoPresets.first?.height, 720)
        let reopened = MobileSettings(store: defaults, directory: directory)
        try reopened.refreshVideoPresets()
        XCTAssertEqual(reopened.videoPresets.first?.name, "Mobile SDR")
        XCTAssertEqual(reopened.volume, settings.volume)
        XCTAssertEqual(reopened.waveformGain, 2.5)
        XCTAssertEqual(reopened.spectrumBrightness, -1)
        XCTAssertEqual(reopened.spectrumContrast, 1.75)
        XCTAssertEqual(reopened.shortcut(.saveProject), settings.shortcut(.saveProject))
    }

    func testGlobalWorkspaceFlagsStayLocalAcrossSettingsImportAndReopen() async throws {
        let directory = URL.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let fixture = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "DesktopSettingsV4", withExtension: "aegisettings"))
        let suite = "settings-tests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        defaults.set(try JSONEncoder().encode(["TimelineSnapEnabled": SettingsJSON.bool(false)]),
                     forKey: "settings.desktop-overrides")
        let settings = MobileSettings(store: defaults, directory: directory)
        XCTAssertEqual(settings.value("TimelineSnapEnabled"), .bool(false))
        settings.set("SubtitleListHideTimes", .bool(true))
        settings.showsTimelineDragOffset = false
        let sidecar = directory.appending(path: "AegiNext/config.user.json")
        XCTAssertTrue(FileManager.default.fileExists(atPath: sidecar.path))
        let portable = directory.appending(path: "Portable.aegisettings")
        try await settings.exportData().write(to: portable)
        let package = try SettingsPackage.inspect(portable)
        XCTAssertNil(package.preferences["TimelineSnapEnabled"])
        XCTAssertNil(package.preferences["SubtitleListHideTimes"])
        try await settings.importFrom(fixture)
        let reopened = MobileSettings(store: defaults, directory: directory)
        XCTAssertEqual(reopened.value("TimelineSnapEnabled"), .bool(false))
        XCTAssertEqual(reopened.value("SubtitleListHideTimes"), .bool(true))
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
