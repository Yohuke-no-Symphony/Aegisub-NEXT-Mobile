import SwiftUI

struct TimingSettingsPanel: View {
    @Bindable var settings = MobileSettings.shared

    var body: some View {
        Form {
            Section("起止时间") {
                Toggle("提前入点", isOn: $settings.timingPostProcessor.leadInEnabled)
                time("提前时间", value: $settings.timingPostProcessor.leadInMilliseconds)
                Toggle("延后出点", isOn: $settings.timingPostProcessor.leadOutEnabled)
                time("延后时间", value: $settings.timingPostProcessor.leadOutMilliseconds)
            }
            Section("相邻字幕") {
                Toggle("调整相邻字幕", isOn: $settings.timingPostProcessor.adjacencyEnabled)
                time("最大间隔", value: $settings.timingPostProcessor.maximumGapMilliseconds)
                time("最大重叠", value: $settings.timingPostProcessor.maximumOverlapMilliseconds)
                Stepper(value: $settings.timingPostProcessor.biasPercent, in: 0...100, step: 1) {
                    LabeledContent("前条偏置", value: "\(settings.timingPostProcessor.biasPercent)%")
                }
            }
            Section("视频关键帧") {
                Toggle("吸附到视频关键帧", isOn: $settings.timingPostProcessor.keyframeSnapEnabled)
                time("入点前", value: $settings.timingPostProcessor.startBeforeMilliseconds)
                time("入点后", value: $settings.timingPostProcessor.startAfterMilliseconds)
                time("出点前", value: $settings.timingPostProcessor.endBeforeMilliseconds)
                time("出点后", value: $settings.timingPostProcessor.endAfterMilliseconds)
            }
        }
        .navigationTitle("事件后续处理器")
    }

    private func time(_ label: LocalizedStringKey, value: Binding<Int>) -> some View {
        Stepper(value: value, in: 0...5000, step: 10) {
            LabeledContent { Text("\(value.wrappedValue) ms") } label: { Text(label) }
        }
    }
}
