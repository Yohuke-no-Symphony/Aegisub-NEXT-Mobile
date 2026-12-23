import AVFoundation
import SwiftUI
import UniformTypeIdentifiers

struct VoiceLibraryView: View {
    let session: WorkbenchSession
    let store: EffectLibrarySession
    @Binding var exportFile: ExportedEffectLibrary?
    @Binding var busy: Bool
    @Binding var error: String?
    let importPackage: () -> Void

    @State private var library: VoiceLibraryState?
    @State private var expanded: UUID?
    @State private var hashes: Set<String> = []
    @State private var models: Set<UUID> = []
    @State private var roleName = ""
    @State private var editingID: UUID?
    @State private var naming = false
    @State private var pickingSample = false
    @State private var pendingRemoval: VoiceRequest?
    @State private var player: AVAudioPlayer?
    @State private var working = false
    private let palette = ["#6C9BDD", "#E09A66", "#62B4A4", "#B193D1", "#D67986", "#A7AA65", "#78AAC0"]

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                ResourceLibraryAction("新建角色") { editName(nil) }
                    .accessibilityIdentifier("library.voice.create")
                ResourceLibraryAction("导入声库", action: importPackage)
                if working { ProgressView() }
            }
            if let library {
                if library.voices.isEmpty { Text("暂无角色").foregroundStyle(.secondary) }
                ForEach(library.voices) { role in
                    VStack(alignment: .leading, spacing: 10) {
                        heading(role)
                        if expanded == role.id { details(role, extractor: library.extractor) }
                    }
                    .padding(12)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(WorkbenchTheme.panel, in: .rect(cornerRadius: 10))
                }
            } else {
                RoundedRectangle(cornerRadius: 8).fill(WorkbenchTheme.separator).frame(height: 48)
            }
        }
        .task {
            do { library = try await store.voices() }
            catch { self.error = error.localizedDescription }
        }
        .onDisappear { player?.stop() }
        .alert("角色名称", isPresented: $naming) {
            TextField("名称", text: $roleName)
            Button("取消", role: .cancel) {}
            Button("保存") {
                run(VoiceRequest(action: editingID == nil ? "create" : "rename", id: editingID, name: roleName))
            }.disabled(roleName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
        }
        .confirmationDialog("确认删除？", isPresented: Binding(get: { pendingRemoval != nil }, set: {
            if !$0 { pendingRemoval = nil }
        }), presenting: pendingRemoval) { request in
            Button("删除", role: .destructive) { run(request) }
            Button("取消", role: .cancel) {}
        }
        .fileImporter(isPresented: $pickingSample, allowedContentTypes: [.audio, .movie]) { result in
            guard let expanded else { return }
            perform { library = try await store.registerVoiceFile(result.get(), roleID: expanded) }
        }
    }

    private func heading(_ role: VoiceRole) -> some View {
        HStack {
            Button {
                player?.stop()
                expanded = expanded == role.id ? nil : role.id
                hashes.removeAll()
                models.removeAll()
            } label: {
                HStack {
                    Circle().fill(StyleColor.color(role.color)).frame(width: 14, height: 14)
                    Text(verbatim: role.name).font(.headline)
                    Spacer()
                    Text(verbatim: "\(role.samples.count) / \(role.models.count)").foregroundStyle(.secondary)
                    Image(systemName: expanded == role.id ? "chevron.up" : "chevron.down")
                }.contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("library.voice.\(role.id)")
            Menu {
                Button("重命名") { editName(role) }
                Menu("颜色") {
                    ForEach(palette, id: \.self) { color in
                        Button {
                            run(VoiceRequest(action: "color", id: role.id, color: color))
                        } label: {
                            Label(color, systemImage: role.color == color ? "checkmark.circle.fill" : "circle.fill")
                                .foregroundStyle(StyleColor.color(color))
                        }
                    }
                }
                Button("删除角色", role: .destructive) {
                    pendingRemoval = VoiceRequest(action: "delete", id: role.id)
                }
            } label: {
                Label("更多", systemImage: "ellipsis.circle").labelStyle(.iconOnly).frame(width: 40, height: 40)
            }
        }
    }

    @ViewBuilder
    private func details(_ role: VoiceRole, extractor: String?) -> some View {
        HStack {
            Text("声样").font(.headline)
            Spacer()
            Menu("添加声样") {
                Button("从文件添加") { pickingSample = true }
                Button("从播放选区添加") {
                    guard let range = session.playbackRange else { return }
                    perform {
                        library = try await session.registerVoiceRange(roleID: role.id, start: range.start,
                                                                       end: range.end, source: "range")
                    }
                }.disabled(session.playbackRange == nil || session.media.selectedAudioTrackID == nil)
            }.accessibilityIdentifier("library.voice.sample")
        }
        Text("声样时长须大于 3 秒且不超过 30 秒。").font(.caption).foregroundStyle(.secondary)
        ForEach(role.samples) { sample in
            HStack {
                check(sample.id, selected: $hashes)
                VStack(alignment: .leading) {
                    Text(verbatim: sample.fileName ?? String(sample.id.prefix(10))).lineLimit(1)
                    if let start = sample.start, let end = sample.end {
                        HStack(spacing: 4) {
                            Text(sample.source == "utterance" ? "独讲候选" : "播放选区")
                            Text(verbatim: String(format: "%.3f–%.3f s", start, end))
                        }.font(.caption2.monospacedDigit()).foregroundStyle(.secondary)
                    }
                    Canvas { context, size in
                        let width = size.width / CGFloat(max(1, sample.peaks.count))
                        for (i, peak) in sample.peaks.enumerated() {
                            let height = max(1, CGFloat(peak) * size.height)
                            context.fill(Path(CGRect(x: CGFloat(i) * width, y: (size.height - height) / 2,
                                                     width: max(1, width - 1), height: height)), with: .color(.accentColor))
                        }
                    }.frame(height: 24)
                }
                Text(verbatim: String(format: "%.1f s", sample.duration)).font(.caption.monospacedDigit())
                Button {
                    perform {
                        player?.stop()
                        player = try AVAudioPlayer(data: await store.voiceAudio(role.id, hash: sample.id))
                        player?.play()
                    }
                } label: { Label("试听", systemImage: "play.fill").labelStyle(.iconOnly).padding(6) }
                Button(role: .destructive) {
                    pendingRemoval = VoiceRequest(action: "deleteSample", id: role.id, hash: sample.id)
                } label: { Label("删除声样", systemImage: "trash").labelStyle(.iconOnly).padding(6) }
            }
        }
        Divider()
        Text("声纹模型").font(.headline)
        if let extractor {
            Text(verbatim: extractor).font(.caption).foregroundStyle(.secondary)
        } else {
            Text("请先安装并选用声纹提取器。").font(.caption).foregroundStyle(.secondary)
        }
        ForEach(role.models) { model in
            HStack {
                check(model.id, selected: $models)
                VStack(alignment: .leading) {
                    Text(verbatim: "v\(model.version) · \(model.extractor)")
                    HStack {
                        Text("声样")
                        Text(verbatim: String(model.count))
                        if let score = model.consistency {
                            Text("一致性")
                            Text(score, format: .percent.precision(.fractionLength(1)))
                        }
                    }.font(.caption).foregroundStyle(.secondary)
                    if !model.compatible { Text("提取器不兼容").font(.caption).foregroundStyle(WorkbenchTheme.warning) }
                }
                Spacer()
                Button(model.active ? "取消应用" : "应用") {
                    run(VoiceRequest(action: "applyModel", id: role.id, modelId: model.active ? nil : model.id))
                }.disabled(!model.compatible && !model.active)
                Button(role: .destructive) {
                    pendingRemoval = VoiceRequest(action: "deleteModel", id: role.id, modelId: model.id)
                } label: { Label("删除模型", systemImage: "trash").labelStyle(.iconOnly).padding(6) }
            }
        }
        HStack {
            Button("训练所选声样") {
                run(VoiceRequest(action: "train", id: role.id, hashes: Array(hashes)))
            }
            .disabled(extractor == nil || hashes.isEmpty || role.samples.contains { hashes.contains($0.id) && !$0.eligible })
            .accessibilityIdentifier("library.voice.train")
            Menu("导出所选") {
                Button(".aegivoice") { export(role, package: false) }
                Button(".aegilibrary") { export(role, package: true) }
            }.accessibilityIdentifier("library.voice.export")
        }.buttonStyle(.bordered)
    }

    private func check<ID: Hashable>(_ id: ID, selected: Binding<Set<ID>>) -> some View {
        Button {
            if !selected.wrappedValue.insert(id).inserted { selected.wrappedValue.remove(id) }
        } label: {
            Label("选择", systemImage: selected.wrappedValue.contains(id) ? "checkmark.square.fill" : "square")
                .labelStyle(.iconOnly).frame(width: 30, height: 40)
        }.accessibilityAddTraits(selected.wrappedValue.contains(id) ? .isSelected : [])
    }

    private func editName(_ role: VoiceRole?) {
        roleName = role?.name ?? ""
        editingID = role?.id
        naming = true
    }

    private func export(_ role: VoiceRole, package: Bool) {
        perform {
            exportFile = try await store.exportVoice(role.id, hashes: Array(hashes), modelIDs: Array(models), package: package)
        }
    }

    private func run(_ request: VoiceRequest) {
        perform {
            let updated = try await store.voices(request)
            library = updated
            session.media.koumori.speech.roles = updated.voices.map(SpeechIdentity.init)
            if let role = updated.voices.first(where: { $0.id == expanded }) {
                hashes.formIntersection(role.samples.map(\.id))
                models.formIntersection(role.models.map(\.id))
            }
        }
    }

    private func perform(_ work: @MainActor @escaping () async throws -> Void) {
        guard !busy else { return }
        working = true
        busy = true
        Task {
            defer { busy = false; working = false }
            do { try await work() }
            catch is CancellationError { return }
            catch { self.error = error.localizedDescription }
        }
    }
}
