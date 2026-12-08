import SwiftUI

struct SettingsPanel: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(\.locale) private var locale
    @Bindable var settings = MobileSettings.shared
    @State private var importing = false
    @State private var exporting = false
    @State private var exportDocument: WorkbenchDocument?
    @State private var errorMessage: String?
    @State private var importComplete = false

    var body: some View {
        NavigationStack {
            List {
                NavigationLink("快捷键", destination: ShortcutSettingsPanel())
                NavigationLink("配色", destination: colors)
                NavigationLink("外观和语言", destination: appearance)
                    .accessibilityIdentifier("settings.appearance")
                NavigationLink("事件后续处理器", destination: TimingSettingsPanel())
                NavigationLink("音频分析", destination: audioAnalysis)
                NavigationLink("预览", destination: preview)
                NavigationLink("压制预设", destination: VideoPresetSettingsPanel())
                Section("导入和导出") {
                    Button("导入设置", systemImage: "square.and.arrow.down") { importing = true }
                    Button("导出设置", systemImage: "square.and.arrow.up") { export() }
                    if let version = settings.importedVersion { LabeledContent("桌面设置包版本", value: "v\(version)") }
                    if settings.transferInProgress { ProgressView() }
                }
                .disabled(settings.transferInProgress)
            }
            .navigationTitle("设置")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("关闭") { dismiss() }
                        .accessibilityIdentifier("settings.close")
                }
            }
        }
        .accessibilityIdentifier("settings.sheet")
        .fileImporter(isPresented: $importing, allowedContentTypes: [SettingsPackage.type, .zip]) { result in
            Task {
                do {
                    try await settings.importFrom(result.get())
                    importComplete = true
                } catch { errorMessage = error.localizedDescription }
            }
        }
        .fileExporter(isPresented: $exporting, document: exportDocument, contentType: SettingsPackage.type,
                      defaultFilename: "AegiNext") { result in
            if case .failure(let error) = result { errorMessage = error.localizedDescription }
            exportDocument = nil
        }
        .alert("已导入设置", isPresented: $importComplete) {
            Button("好") {}
        } message: {
            Text("移动端支持的设置已应用，桌面专属配置会随设置包导回 PC。")
        }
        .alert("设置传输失败", isPresented: Binding(get: { errorMessage != nil }, set: { if !$0 { errorMessage = nil } })) {
            Button("好") { errorMessage = nil }
        } message: {
            Text(errorMessage ?? "")
        }
    }

    private var appearance: some View {
        Form {
            Picker("外观", selection: $settings.appearance) {
                ForEach(MobileSettings.Appearance.allCases) { Text($0.title).tag($0) }
            }
            Picker("语言", selection: $settings.language) {
                Text("跟随系统").tag("system")
                Text(verbatim: "简体中文").tag("zh-CN")
                Text(verbatim: "English").tag("en-US")
                if !["system", "zh-CN", "en-US"].contains(settings.language) {
                    Text(settings.language).tag(settings.language)
                }
            }
            .accessibilityIdentifier("settings.appearance.language")
            Section("时间线") {
                Toggle("显示拖动偏移提示", isOn: $settings.showsTimelineDragOffset)
                    .accessibilityIdentifier("settings.timeline.dragOffsetTooltip")
            }
        }
        .navigationTitle("外观和语言")
    }

    private var colors: some View {
        Form {
            Section("工作台") {
                ColorPicker("强调色", selection: $settings.accentColor, supportsOpacity: false)
            }
            Section("音频分析") {
                color("波形", key: \.waveformColor)
                color("语谱低能量", key: \.spectrumLowColor, opacity: false)
                color("语谱中能量", key: \.spectrumMidColor, opacity: false)
                color("语谱高能量", key: \.spectrumHighColor, opacity: false)
            }
            Section("时间线") {
                color("选中的片段", key: \.selectedClipColor)
                color("未选中的片段", key: \.inactiveClipColor)
                color("入点", key: \.clipStartColor)
                color("出点", key: \.clipEndColor)
            }
        }
        .navigationTitle("配色")
    }

    private func color(_ title: LocalizedStringKey, key: ReferenceWritableKeyPath<MobileSettings, String>,
                       opacity: Bool = true) -> some View {
        ColorPicker(title, selection: Binding(get: { StyleColor.color(settings[keyPath: key]) },
                                              set: { settings[keyPath: key] = StyleColor.hex($0) }),
                    supportsOpacity: opacity)
    }

    private var audioAnalysis: some View {
        Form {
            Section("显示参数") {
                audioTrackHeight("波形轨道高度", track: .waveform, id: "settings.waveformTrackHeight")
                audioTrackHeight("语谱轨道高度", track: .spectrogram, id: "settings.spectrogramTrackHeight")
                slider("波形增益", value: $settings.waveformGain, in: 0.25...8,
                       display: multiplier(settings.waveformGain), id: "settings.waveformGain")
                slider("语谱亮度", value: $settings.spectrumBrightness, in: -1...1,
                       display: multiplier(pow(2, settings.spectrumBrightness)), id: "settings.spectrumBrightness")
                slider("语谱对比度", value: $settings.spectrumContrast, in: 0.25...4,
                       display: multiplier(settings.spectrumContrast), id: "settings.spectrumContrast")
            }
            NavigationLink("分析参数") { AudioRecipeSettingsPanel() }
            Section("Koumori") {
                Stepper(value: $settings.koumoriSnapMilliseconds, in: 1...1000, step: 1) {
                    LabeledContent("智能吸附最大距离", value: "\(settings.koumoriSnapMilliseconds) ms")
                }
            }
        }
        .navigationTitle("音频分析")
    }

    private func audioTrackHeight(_ title: LocalizedStringKey, track: TimelineAudioTrack, id: String) -> some View {
        Stepper(value: Binding(get: { settings.audioTrackHeights[track] },
                               set: { settings.setAudioTrackHeight(track, to: $0) }),
                in: TimelineAudioTrackHeights.range) {
            LabeledContent(title) {
                Text(verbatim: settings.audioTrackHeights[track].formatted(.number.locale(locale)) + " pt")
                    .monospacedDigit()
            }
        }
        .accessibilityIdentifier(id)
    }

    private var preview: some View {
        Form {
            slider("播放音量", value: $settings.volume, in: 0...1,
                   display: settings.volume.formatted(.percent.precision(.fractionLength(0)).locale(locale)),
                   id: "settings.volume")
            Picker("预览质量", selection: $settings.previewQuality) {
                ForEach(MobilePreviewQuality.allCases, id: \.self) { quality in
                    Text(quality.title).tag(quality)
                }
            }
            Stepper(value: $settings.auditionMilliseconds, in: 100...5000, step: 100) {
                LabeledContent("字幕前后试听", value: "\(settings.auditionMilliseconds) ms")
            }
        }
        .navigationTitle("预览")
    }

    private func multiplier(_ value: Double) -> String {
        value.formatted(.number.precision(.fractionLength(0...2)).locale(locale)) + "×"
    }

    private func slider(_ title: LocalizedStringKey, value: Binding<Double>, in range: ClosedRange<Double>,
                        display: String, id: String) -> some View {
        VStack(alignment: .leading) {
            LabeledContent {
                Text(verbatim: display).monospacedDigit()
            } label: {
                Text(title)
            }
            .accessibilityHidden(true)

            Slider(value: value, in: range)
                .accessibilityLabel(Text(title))
                .accessibilityValue(Text(verbatim: display))
                .accessibilityIdentifier(id)
        }
    }

    private func export() {
        Task {
            do {
                exportDocument = WorkbenchDocument(bytes: try await settings.exportData())
                exporting = true
            } catch { errorMessage = error.localizedDescription }
        }
    }
}
