import Foundation
import Observation
import SwiftUI

@MainActor
@Observable
final class MobileSettings {
    static let shared = MobileSettings()
    private let source: URL
    private let workspaceURL: URL
    private var workspacePreferences = MobileWorkspacePreferences()
    private let store: UserDefaults
    private var imported: SettingsPackage.Contents?
    private var overrides: [String: SettingsJSON] = [:]
    private(set) var shortcutRows: [SettingsJSON] = []
    private let videoLibrary: URL
    private(set) var libraryVideoRows: [LibraryExportPreset] = []
    private var localPresets: [MobileVideoPreset] = []
    private(set) var transferInProgress = false
    private(set) var audioTrackHeights = TimelineAudioTrackHeights()

    enum Appearance: Int, CaseIterable, Identifiable {
        case system, light, dark
        var id: Self { self }
        var scheme: ColorScheme? {
            switch self {
            case .system: nil
            case .light: .light
            case .dark: .dark
            }
        }
        var title: LocalizedStringKey {
            switch self {
            case .system: "跟随系统"
            case .light: "浅色"
            case .dark: "深色"
            }
        }
    }

    init(store: UserDefaults = .standard, directory: URL = .applicationSupportDirectory) {
        self.store = store
        videoLibrary = directory.appending(path: "AegiNext/EffectLibrary")
        source = directory.appending(path: "AegiNextSettings/desktop.aegisettings")
        workspaceURL = directory.appending(path: "AegiNext/config.user.json")
        if let data = store.data(forKey: "settings.desktop-overrides") {
            overrides = (try? JSONDecoder().decode([String: SettingsJSON].self, from: data)) ?? [:]
        }
        if let data = store.data(forKey: "settings.local-video-presets") {
            localPresets = (try? JSONDecoder().decode([MobileVideoPreset].self, from: data)) ?? []
        }
        for track in TimelineAudioTrack.allCases {
            if let height = store.object(forKey: track.heightPreferenceKey) as? Int,
               TimelineAudioTrackHeights.range.contains(height) {
                audioTrackHeights[track] = height
            }
        }
        if FileManager.default.fileExists(atPath: source.path) { imported = try? SettingsPackage.inspect(source) }
        if imported == nil && overrides["Koumori.Enabled"] == nil {
            overrides["Koumori.Enabled"] = .bool(true)
        }
        loadWorkspacePreferences()
        refreshShortcutRows()
    }

    var appearance: Appearance {
        get { Appearance(rawValue: value("Theme")?.integer ?? 0) ?? .system }
        set { set("Theme", .number(Double(newValue.rawValue))) }
    }

    var language: String {
        get { value("Language")?.text ?? "system" }
        set { set("Language", .string(newValue)) }
    }

    var locale: Locale { language == "system" ? .autoupdatingCurrent : Locale(identifier: language) }

    var accentColor: Color {
        get { color("AccentColor").map { StyleColor.color($0) } ?? WorkbenchTheme.defaultAccent }
        set { set("AccentColor", .string(StyleColor.hex(newValue))) }
    }

    var waveformColor: String {
        get { color("AudioGraph.Waveform") ?? "#79D5DBB0" }
        set { set("AudioGraph.Waveform", .string(newValue)) }
    }
    var spectrumLowColor: String {
        get { color("AudioGraph.Low") ?? "#121C16" }
        set { set("AudioGraph.Low", .string(newValue)) }
    }
    var spectrumMidColor: String {
        get { color("AudioGraph.Mid") ?? "#2F53AC" }
        set { set("AudioGraph.Mid", .string(newValue)) }
    }
    var spectrumHighColor: String {
        get { color("AudioGraph.High") ?? "#FFF816" }
        set { set("AudioGraph.High", .string(newValue)) }
    }
    var clipStartColor: String {
        get { color("TimelineClips.StartLine") ?? "#75D4A4" }
        set { set("TimelineClips.StartLine", .string(newValue)) }
    }
    var clipEndColor: String {
        get { color("TimelineClips.EndLine") ?? "#EB8795" }
        set { set("TimelineClips.EndLine", .string(newValue)) }
    }
    var selectedClipColor: String {
        get { color("TimelineClips.SelectedClip") ?? "#4568DCB8" }
        set { set("TimelineClips.SelectedClip", .string(newValue)) }
    }
    var inactiveClipColor: String {
        get { color("TimelineClips.InactiveClip") ?? "#8490A033" }
        set { set("TimelineClips.InactiveClip", .string(newValue)) }
    }

    var waveformGain: Double {
        get { bounded("AudioAnalysis.Display.WaveformGain", fallback: 1, range: 0.25...8) }
        set { set("AudioAnalysis.Display.WaveformGain", .number(newValue)) }
    }
    var spectrumBrightness: Double {
        get { log2(bounded("AudioAnalysis.Display.SpectrumBrightness", fallback: 1, range: 0.5...2)) }
        set { set("AudioAnalysis.Display.SpectrumBrightness", .number(pow(2, newValue))) }
    }
    var spectrumContrast: Double {
        get { bounded("AudioAnalysis.Display.SpectrumContrast", fallback: 1, range: 0.25...4) }
        set { set("AudioAnalysis.Display.SpectrumContrast", .number(newValue)) }
    }

    func setAudioTrackHeight(_ track: TimelineAudioTrack, to height: Int) {
        var heights = audioTrackHeights
        heights[track] = height
        guard heights != audioTrackHeights else { return }
        audioTrackHeights = heights
        store.set(heights[track], forKey: track.heightPreferenceKey)
    }

    var auditionMilliseconds: Int {
        get { value("SubtitleAuditionMilliseconds")?.integer ?? 500 }
        set { set("SubtitleAuditionMilliseconds", .number(Double(newValue))) }
    }
    var volume: Double {
        get { bounded("Volume", fallback: 1, range: 0...1) }
        set { set("Volume", .number(newValue)) }
    }
    var previewQuality: MobilePreviewQuality {
        get { value("PreviewQuality")?.integer.flatMap(MobilePreviewQuality.init(rawValue:)) ?? .low }
        set { set("PreviewQuality", .number(Double(newValue.rawValue))) }
    }
    var showsTimelineDragOffset: Bool {
        get { value("TimelineDragOffsetTooltipEnabled")?.boolean ?? true }
        set { set("TimelineDragOffsetTooltipEnabled", .bool(newValue)) }
    }
    var previewBuffer: Double { previewQuality == .high ? 3 : 1 }

    var timingPostProcessor: MobileTimingPostProcessor {
        get {
            guard let raw = value("TimingPostProcessor.Options"), let data = try? JSONEncoder().encode(raw) else { return .init() }
            return (try? JSONDecoder().decode(MobileTimingPostProcessor.self, from: data)) ?? .init()
        }
        set {
            guard let data = try? JSONEncoder().encode(newValue),
                  let raw = try? JSONDecoder().decode(SettingsJSON.self, from: data) else { return }
            set("TimingPostProcessor.Options", raw)
        }
    }

    var colorTags: [MobileColorTag] {
        imported?.colorTags?["tags"]?.elements.compactMap { row in
            guard let id = row["id"]?.text, let name = row["name"]?.text, let color = row["colorHex"]?.text else { return nil }
            return MobileColorTag(id: id.lowercased(), name: name, color: color)
        } ?? []
    }

    var videoPresets: [MobileVideoPreset] {
        libraryVideoRows.compactMap { row in
            guard var preset = row.mobile else { return nil }
            if let local = localPresets.first(where: { $0.id == preset.id }),
               (local.librarySettings ?? local.desktopRow(version: 3)["settings"]) == row.settings {
                preset = local
                preset.librarySettings = nil
                preset.name = row.name
            }
            return preset
        }
    }

    var savedVideoPresets: [MobileVideoPreset] { videoPresets }

    func refreshVideoPresets() throws {
        let migrated = "settings.library-video-presets.v1"
        if !store.bool(forKey: migrated) {
            if !localPresets.isEmpty {
                try updateLibrary("migrate", exports: .object(["version": .number(3), "presets":
                    .array(localPresets.map { $0.desktopRow(version: 3) })]))
            }
            if let imported, imported.version < 6 { try updateLibrary("migrate", exports: imported.exportPresets) }
            store.set(true, forKey: migrated)
        }
        try updateLibrary("list")
    }

    private func updateLibrary(_ action: String, exports: SettingsJSON? = nil, id: UUID? = nil) throws {
        let request = LibraryVideoRequest(directory: videoLibrary.path, action: action, exportPresets: exports, id: id)
        libraryVideoRows = try EngineSession().query(request, as: LibraryVideoResponse.self).presets
    }

    func save(_ preset: MobileVideoPreset) throws {
        try refreshVideoPresets()
        let existing = libraryVideoRows.first { UUID(uuidString: $0.id) == preset.id }
        let previous = videoPresets.first { $0.id == preset.id }
        guard existing == nil || previous != nil else { throw CocoaError(.fileWriteUnknown) }
        let row = preset.libraryRow(editing: existing, previous: previous)
        try updateLibrary("upsert", exports: .object(["version": .number(3), "presets": .array([row])]))
        var saved = preset
        saved.librarySettings = libraryVideoRows.first { UUID(uuidString: $0.id) == preset.id }?.settings
        localPresets.removeAll { $0.id == preset.id }
        localPresets.append(saved)
        store.set(try JSONEncoder().encode(localPresets), forKey: "settings.local-video-presets")
    }

    func removeVideoPreset(_ id: UUID) throws {
        try updateLibrary("delete", id: id)
        localPresets.removeAll { $0.id == id }
        store.set(try JSONEncoder().encode(localPresets), forKey: "settings.local-video-presets")
    }

    var importedVersion: Int? { imported?.version }

    func importFrom(_ url: URL) async throws {
        guard !transferInProgress else { return }
        transferInProgress = true
        defer { transferInProgress = false }
        try refreshVideoPresets()
        let incoming = try await SettingsPackage.importFile(url, to: source) { incoming in
            if incoming.version < 6 { try self.updateLibrary("migrate", exports: incoming.exportPresets) }
        }
        imported = incoming
        overrides = [:]
        refreshShortcutRows()
        persistOverrides()
    }

    func exportData() async throws -> Data {
        guard !transferInProgress else { throw CocoaError(.fileWriteUnknown) }
        transferInProgress = true
        defer { transferInProgress = false }
        guard let archive = imported == nil ? SettingsPackage.baseline : source else { throw CocoaError(.fileNoSuchFile) }
        let contents = try imported ?? SettingsPackage.inspect(archive)
        let preferences = overrides.sorted(by: { $0.key < $1.key }).reduce(contents.preferences) { result, entry in
            result.replacing(Self.keys(entry.key)[...], with: entry.value)
        }
        return try await SettingsPackage.exportFile(source: archive, preferences: overrides.isEmpty ? nil : preferences,
                                                   exports: nil)
    }

    func value(_ path: String) -> SettingsJSON? {
        if MobileWorkspacePreferences.controls(path) { return workspacePreferences.values[path] }
        if let override = overrides[path] { return override }
        return Self.keys(path).reduce(imported?.preferences) { $0?[$1] }
    }

    func set(_ path: String, _ value: SettingsJSON) {
        if MobileWorkspacePreferences.controls(path) {
            guard workspacePreferences.values[path] != value else { return }
            workspacePreferences.values[path] = value
            _ = persistWorkspacePreferences()
            return
        }
        overrides[path] = value
        if path == "ShortcutBindings" { refreshShortcutRows() }
        persistOverrides()
    }

    func reset(_ path: String) {
        if MobileWorkspacePreferences.controls(path) {
            workspacePreferences.values[path] = nil
            _ = persistWorkspacePreferences()
            return
        }
        overrides[path] = nil
        if path == "ShortcutBindings" { refreshShortcutRows() }
        persistOverrides()
    }

    private func loadWorkspacePreferences() {
        if let bytes = try? Data(contentsOf: workspaceURL),
           let previous = try? JSONDecoder().decode(MobileWorkspacePreferences.self, from: bytes), previous.version == 1 {
            workspacePreferences = previous
        } else {
            var legacy = workspacePreferences.values
            let visible = ["TimelineClassicTimingEnabled", "TimelineSnapEnabled", "TimelineStepEnabled",
                           "TimelineAutoSeekEnabled", "TimelineSpectrumVisible", "TimelineWaveformVisible",
                           "Koumori.SnapEnabled", "MaskSnapEnabled", "SubtitleListHideTimes", "SubtitleListHideDuration"]
            for path in visible {
                legacy[path] = overrides[path] ?? Self.keys(path).reduce(imported?.preferences) { $0?[$1] }
            }
            workspacePreferences = MobileWorkspacePreferences(values: legacy)
            guard persistWorkspacePreferences() else { return }
        }
        let formal = overrides.filter { !MobileWorkspacePreferences.controls($0.key) }
        if formal != overrides {
            overrides = formal
            persistOverrides()
        }
    }

    private func persistWorkspacePreferences() -> Bool {
        do {
            try FileManager.default.createDirectory(at: workspaceURL.deletingLastPathComponent(),
                                                    withIntermediateDirectories: true)
            try JSONEncoder().encode(workspacePreferences).write(to: workspaceURL, options: .atomic)
            return true
        } catch {
            NSLog("AegiNext workspace settings write: %@", error.localizedDescription)
            return false
        }
    }

    private func refreshShortcutRows() {
        let desktop = imported?.preferences["ShortcutBindings"]?.elements
        let local = overrides["ShortcutBindings"]?.elements
        let originalDesktopRows = desktop ?? (FileManager.default.fileExists(atPath: source.path) ? nil : [])
        shortcutRows = MobileShortcutMigration.resolve(local ?? desktop ?? Self.defaultShortcutRows,
                                                       defaults: Self.defaultShortcutRows,
                                                       originalDesktopRows: local == nil ? nil : originalDesktopRows)
        if let local, local != shortcutRows {
            overrides["ShortcutBindings"] = .array(shortcutRows)
        }
    }

    private func persistOverrides() {
        store.set(try? JSONEncoder().encode(overrides), forKey: "settings.desktop-overrides")
    }

    private static func keys(_ path: String) -> [String] { path.split(separator: ".").map(String.init) }

    private func bounded(_ path: String, fallback: Double, range: ClosedRange<Double>) -> Double {
        min(range.upperBound, max(range.lowerBound, value(path)?.numeric ?? fallback))
    }

    private func color(_ path: String) -> String? {
        guard let hex = value(path)?.text, hex.first == "#", [7, 9].contains(hex.count),
              UInt32(hex.dropFirst(), radix: 16) != nil else { return nil }
        return hex
    }
}
