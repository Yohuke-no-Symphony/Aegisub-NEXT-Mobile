import SwiftUI

struct VideoPresetSettingsPanel: View {
    let settings = MobileSettings.shared
    @State private var draft: MobileVideoPreset?

    let changed: () async -> Void
    @State private var removing: LibraryExportPreset?
    @State private var error: String?

    var body: some View {
        Group {
            ResourceLibraryAction("新建压制预设", wide: true) {
                draft = MobileVideoPreset(id: UUID(), name: "", height: nil, quality: .balanced)
            }
            .accessibilityIdentifier("library.new.videoPreset")
            ForEach(settings.libraryVideoRows) { row in
                HStack {
                    Button(row.name) { draft = settings.videoPresets.first { $0.id.uuidString == row.id.uppercased() } }
                        .disabled(row.mobile == nil)
                    if row.mobile == nil { Text("仅桌面端").font(.caption).foregroundStyle(.secondary) }
                    Spacer()
                    Button("删除", systemImage: "trash", role: .destructive) { removing = row }
                        .labelStyle(.iconOnly)
                }
            }
        }
        .sheet(item: $draft, onDismiss: { Task { await changed() } }) { value in
            NavigationStack { Editor(preset: value) }
                .presentationDetents([.medium, .large])
        }
        .confirmationDialog("删除压制预设", isPresented: Binding(get: { removing != nil }, set: { if !$0 { removing = nil } }),
                            presenting: removing) { row in
            Button("删除", role: .destructive) {
                guard let id = UUID(uuidString: row.id) else { return }
                do { try settings.removeVideoPreset(id); Task { await changed() } }
                catch { self.error = error.localizedDescription }
            }
        } message: { row in Text(row.name) }
        .alert("压制预设", isPresented: Binding(get: { error != nil }, set: { if !$0 { error = nil } })) {
            Button("好") {}
        } message: { Text(error ?? "") }
    }

    private struct Editor: View {
        @Environment(\.dismiss) private var dismiss
        let preset: MobileVideoPreset
        @State private var error: String?
        @State private var name: String
        @State private var draft: BurnInSettingsDraft

        init(preset: MobileVideoPreset) {
            self.preset = preset
            _name = State(initialValue: preset.name)
            _draft = State(initialValue: BurnInSettingsDraft(preset.options))
        }

        var body: some View {
            Form {
                if let error { Text(error).foregroundStyle(.red) }
                TextField("名称", text: $name).accessibilityIdentifier("library.name")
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
                        let name = cleanName
                        do {
                            try MobileSettings.shared.save(MobileVideoPreset(id: preset.id, name: name, height: options.height,
                                quality: options.quality, videoBitrate: options.videoBitrate, audioBitrate: options.audioBitrate,
                                muteAudio: options.muteAudio, encoder: options.encoder))
                            dismiss()
                        } catch { self.error = error.localizedDescription }
                    }
                    .accessibilityIdentifier("library.save")
                    .disabled(cleanName.isEmpty || cleanName.utf16.count > 128 || draft.options == nil || MobileSettings.shared.libraryVideoRows.contains {
                        UUID(uuidString: $0.id) != preset.id && $0.name.caseInsensitiveCompare(cleanName) == .orderedSame
                    })
                }
            }
        }

        private var cleanName: String { name.trimmingCharacters(in: .whitespacesAndNewlines).precomposedStringWithCanonicalMapping }
    }
}
