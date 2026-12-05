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
        let preset: MobileVideoPreset
        @State private var name: String
        @State private var draft: BurnInSettingsDraft

        init(preset: MobileVideoPreset) {
            self.preset = preset
            _name = State(initialValue: preset.name)
            _draft = State(initialValue: BurnInSettingsDraft(preset.options))
        }

        var body: some View {
            Form {
                TextField("名称", text: $name)
                BurnInSettingsFields(draft: $draft)
                Toggle("移除音频", isOn: $draft.muteAudio)
            }
            .navigationTitle("压制预设")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("保存") {
                        guard let options = draft.options else { return }
                        let name = String(cleanName.prefix(80)).precomposedStringWithCanonicalMapping
                        MobileSettings.shared.save(MobileVideoPreset(id: preset.id, name: name, height: options.height,
                            quality: options.quality, videoBitrate: options.videoBitrate, audioBitrate: options.audioBitrate,
                            muteAudio: options.muteAudio, encoder: options.encoder))
                        dismiss()
                    }
                    .disabled(cleanName.isEmpty || draft.options == nil || MobileSettings.shared.videoPresets.contains {
                        $0.id != preset.id && $0.name.caseInsensitiveCompare(cleanName) == .orderedSame
                    })
                }
            }
        }

        private var cleanName: String { name.trimmingCharacters(in: .whitespacesAndNewlines) }
    }
}
