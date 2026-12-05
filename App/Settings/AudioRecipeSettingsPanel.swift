import SwiftUI

struct AudioRecipeSettingsPanel: View {
    let settings = MobileSettings.shared
    @State private var recipe = MobileSettings.shared.audioAnalysisRecipe

    var body: some View {
        Form {
            Section("波形") {
                picker("采样窗口", values: [128, 256, 512, 1024, 2048], selection: $recipe.waveformBaseSamples)
            }
            Section("语谱") {
                picker("采样率", values: [8000, 16000, 24000, 48000], selection: $recipe.spectrumSampleRate)
                picker("FFT 大小", values: [512, 1024, 2048, 4096], selection: $recipe.fftSize)
                picker("窗口重叠", values: [2, 4, 8], selection: $recipe.hopDivisor)
                picker("频率分带", values: [64, 128, 256, 512], selection: $recipe.frequencyBins)
                Picker("窗函数", selection: $recipe.window) {
                    ForEach(MobileAudioAnalysisRecipe.Window.allCases) { Text($0.title).tag($0) }
                }
                decimal("最低频率（Hz）", value: $recipe.minimumFrequency)
                decimal("最高频率（Hz）", value: $recipe.maximumFrequency)
                decimal("最低强度（dB）", value: $recipe.minimumDecibels)
                decimal("最高强度（dB）", value: $recipe.maximumDecibels)
                Button("恢复默认") { recipe = .init() }
            }
        }
        .navigationTitle("分析参数")
        .toolbar {
            ToolbarItem(placement: .confirmationAction) {
                Button("应用") { settings.audioAnalysisRecipe = recipe }
                    .disabled(!valid || recipe == settings.audioAnalysisRecipe)
            }
        }
        .onChange(of: recipe.spectrumSampleRate) { _, rate in
            recipe.maximumFrequency = min(recipe.maximumFrequency, Double(rate) / 2)
        }
    }

    private var valid: Bool {
        recipe.minimumFrequency >= 10 && recipe.minimumFrequency < recipe.maximumFrequency &&
            recipe.maximumFrequency <= Double(recipe.spectrumSampleRate) / 2 &&
            (-160 ... -10).contains(recipe.minimumDecibels) && (-40 ... 20).contains(recipe.maximumDecibels) &&
            (10 ... 160).contains(recipe.maximumDecibels - recipe.minimumDecibels)
    }

    private func picker(_ label: LocalizedStringKey, values: [Int], selection: Binding<Int>) -> some View {
        Picker(label, selection: selection) { ForEach(values, id: \.self) { Text(String($0)).tag($0) } }
    }

    private func decimal(_ label: LocalizedStringKey, value: Binding<Double>) -> some View {
        LabeledContent {
            TextField(label, value: value, format: .number.grouping(.never))
                .keyboardType(.numbersAndPunctuation)
                .multilineTextAlignment(.trailing)
        } label: { Text(label) }
    }
}
