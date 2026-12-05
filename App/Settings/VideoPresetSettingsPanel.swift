import SwiftUI

struct VideoPresetSettingsPanel: View {
    let settings = MobileSettings.shared
    @State private var draft: MobileVideoPreset?

    var body: some View {
        List {
            Section {
                Button("新建压制预设", systemImage: "plus") {
                    draft = MobileVideoPreset(id: UUID(), name: "", height: nil, quality: .balanced)
                }
                ForEach(settings.savedVideoPresets) { preset in
                    Button(preset.name) { draft = preset }
                        .swipeActions { Button("删除", role: .destructive) { settings.remove(preset) } }
                }
            }
            let supplied = settings.videoPresets.filter { preset in
                !settings.savedVideoPresets.contains { $0.id == preset.id }
            }
            if !supplied.isEmpty {
                Section("PC 压制预设") {
                    ForEach(supplied) { preset in Label(preset.name, systemImage: "film") }
                }
            }
        }
        .navigationTitle("压制预设")
        .sheet(item: $draft) { value in
            NavigationStack { Editor(preset: value) }
                .presentationDetents([.medium, .large])
        }
    }

    private struct Editor: View {
        @Environment(\.dismiss) private var dismiss
        @State var preset: MobileVideoPreset

        var body: some View {
            Form {
                TextField("名称", text: $preset.name)
                Picker("分辨率", selection: $preset.height) {
                    Text("跟随素材").tag(Int?.none)
                    ForEach([480, 720, 1080], id: \.self) { Text("\($0)p").tag(Optional($0)) }
                }
                Picker("质量", selection: $preset.quality) {
                    Text("小文件").tag(BurnInQuality.small)
                    Text("均衡").tag(BurnInQuality.balanced)
                    Text("高质量").tag(BurnInQuality.high)
                }
                Toggle("移除音频", isOn: $preset.muteAudio)
            }
            .navigationTitle("压制预设")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("保存") {
                        preset.name = String(cleanName.prefix(80)).precomposedStringWithCanonicalMapping
                        MobileSettings.shared.save(preset)
                        dismiss()
                    }
                    .disabled(cleanName.isEmpty || MobileSettings.shared.videoPresets.contains {
                        $0.id != preset.id && $0.name.caseInsensitiveCompare(cleanName) == .orderedSame
                    })
                }
            }
        }

        private var cleanName: String { preset.name.trimmingCharacters(in: .whitespacesAndNewlines) }
    }
}
