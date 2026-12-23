import SwiftUI
import Metal
import UniformTypeIdentifiers

struct SpeechSettingsView: View {
    @Bindable var settings: MobileSettings
    @AppStorage("speech.koumori") private var timing = "auto"
    @AppStorage("speech.whisper") private var transcription = "auto"
    @AppStorage("speech.speakers") private var speakers = "auto"
    @AppStorage("speech.imported") private var imported = false
    @State private var models: [SpeechModel] = []
    @State private var work: Task<Void, Never>?
    @State private var fraction: Double = 0
    @State private var error: String?
    @State private var picking = false
    @State private var pickingTiming = false
    @State private var request = SpeechRequest(action: "list")
    @State private var installed = false
    @State private var removing: SpeechModel?

    var body: some View {
        List {
            Section("自动打轴") {
                Toggle("启用 Koumori", isOn: Binding(get: { settings.value("Koumori.Enabled")?.boolean ?? true },
                                                   set: { settings.set("Koumori.Enabled", .bool($0)) }))
                device("计算设备", $timing, engine: "koumori")
                Picker("模型来源", selection: $imported) {
                    Text("随包模型").tag(false)
                    Text("导入的模型").tag(true).disabled(!hasImportedModel)
                }
                Button("导入 Koumori 模型目录") { pickingTiming = true }.disabled(work != nil)
                Stepper(value: $settings.koumoriSnapMilliseconds, in: 1...1000) {
                    LabeledContent("智能吸附最大距离", value: "\(settings.koumoriSnapMilliseconds) ms")
                }
            }
            Section("语音模型") {
                NavigationLink("管理模型") { management }.accessibilityIdentifier("speech.models")
                ForEach(["whisper", "segmentation", "embedding", "extraction"], id: \.self) { kind in
                    let choices = models.filter { $0.kind == kind && $0.installed }
                    Menu {
                        ForEach(choices) { row in
                            Button { run(.init(action: "activate", kind: kind, id: row.id)) } label: {
                                if row.selected { Label(row.name, systemImage: "checkmark") } else { Text(row.name) }
                            }
                        }
                    } label: {
                        LabeledContent(title(kind)) {
                            Text(choices.first(where: \.selected)?.name ?? String(localized: "未选用"))
                        }
                    }
                    .disabled(choices.isEmpty || work != nil)
                }
                device("Whisper 计算设备", $transcription, engine: "whisper")
                device("说话人计算设备", $speakers, engine: "speakers")
            }
            feedback
        }
        .navigationTitle("语音分析")
        .accessibilityIdentifier("settings.speech.page")
        .task { if models.isEmpty { run(.init(action: "list")) } }
        .fileImporter(isPresented: $pickingTiming, allowedContentTypes: [.folder]) { result in
            do { run(.init(action: "import", kind: "koumori"), urls: [try result.get()]) }
            catch { self.error = error.localizedDescription }
        }
    }

    private var hasImportedModel: Bool {
        FileManager.default.fileExists(atPath: MobileSpeech.root.appending(path: "models/koumori/active").path)
    }

    private func title(_ kind: String) -> LocalizedStringKey {
        switch kind {
        case "segmentation": "说话人分段"
        case "embedding": "声纹识别"
        case "extraction": "目标人声提取"
        case "encoder": "Core ML 加速"
        default: "Whisper 转写"
        }
    }

    @ViewBuilder
    private func device(_ label: LocalizedStringKey, _ value: Binding<String>, engine: String) -> some View {
        let gpu = engine != "speakers" && MTLCreateSystemDefaultDevice() != nil
        let coreml = engine == "koumori" || engine == "whisper" && models.contains { $0.kind == "encoder" && $0.installed }
        Picker(label, selection: value) {
            Text("默认").tag("auto")
            Text("Core ML 加速").tag("coreml").disabled(!coreml)
            Text("GPU").tag("gpu").disabled(!gpu)
            Text("CPU").tag("cpu")
        }
        .accessibilityIdentifier("speech.device." + engine)
        if !gpu || !coreml {
            DisclosureGroup("设备不可用的原因") {
                if engine == "speakers" {
                    Text("当前说话人运行库仅支持 CPU。")
                } else {
                    if !gpu { Text("未检测到 Metal 设备。") }
                    if !coreml { Text("请选用兼容的 Whisper 模型并安装对应的 Core ML 加速包。") }
                }
            }
            .font(.footnote)
        }
    }

    private var management: some View {
        List {
            Picker("管理模型", selection: $installed) {
                Text("可安装").tag(false)
                Text("已安装").tag(true)
            }.pickerStyle(.segmented)
            feedback
            Button("导入 Whisper 模型") { pick("whisper") }.disabled(work != nil)
            ForEach(["whisper", "encoder", "segmentation", "embedding", "extraction"], id: \.self) { kind in
                let entries = models.filter { $0.kind == kind && $0.installed == installed }
                if !entries.isEmpty {
                    Section(title(kind)) {
                        ForEach(entries) { model in
                            VStack(alignment: .leading, spacing: 6) {
                                Text(model.name).font(.headline)
                                Text(ByteCountFormatter.string(fromByteCount: model.bytes, countStyle: .file))
                                if !model.source.isEmpty {
                                    Text(verbatim: model.source).font(.caption2).foregroundStyle(.secondary).textSelection(.enabled)
                                }
                                HStack {
                                    if model.installed {
                                        if model.selected { Label("已选用", systemImage: "checkmark") }
                                        else { Button("选用") { run(.init(action: "activate", kind: kind, id: model.id)) } }
                                        Spacer()
                                        Button("卸载", role: .destructive) { removing = model }
                                    } else {
                                        Button("下载") { run(.init(action: "download", kind: kind, id: model.id)) }
                                        if kind != "encoder" {
                                            Button("本地导入") { pick(kind, id: model.id) }
                                        }
                                    }
                                }.buttonStyle(.borderless).disabled(work != nil)
                            }.accessibilityIdentifier("speech.model." + model.key)
                        }
                    }
                }
            }
        }
        .navigationTitle("管理模型")
        .fileImporter(isPresented: $picking, allowedContentTypes: request.kind == "whisper" ? [.data, .folder] : [.data],
                      allowsMultipleSelection: request.kind == "extraction") { result in
            do { run(request, urls: try result.get()) }
            catch { self.error = error.localizedDescription }
        }
        .confirmationDialog("卸载模型", isPresented: Binding(get: { removing != nil }, set: { if !$0 { removing = nil } }),
                            presenting: removing) { model in
            Button("卸载", role: .destructive) { run(.init(action: "remove", kind: model.kind, id: model.id)) }
        } message: { Text($0.name) }
    }

    @ViewBuilder private var feedback: some View {
        if work != nil {
            ProgressView(value: fraction)
            Button("取消") { work?.cancel() }
        }
        if let error { Text(error).foregroundStyle(.red) }
    }

    private func pick(_ kind: String, id: String? = nil) {
        request = .init(action: "import", kind: kind, id: id)
        picking = true
    }

    private func run(_ command: SpeechRequest, urls: [URL] = []) {
        guard work == nil else { return }
        fraction = 0
        error = nil
        work = Task {
            let scopes = urls.filter { $0.startAccessingSecurityScopedResource() }
            defer {
                for url in scopes { url.stopAccessingSecurityScopedResource() }
                work = nil
            }
            do {
                var operation = command
                if !urls.isEmpty { operation.paths = urls.map(\.path) }
                let response = try await MobileSpeech.execute(operation) { value in
                    Task { @MainActor in fraction = value }
                }
                models = response.models ?? []
                if command.kind == "koumori" { imported = true }
            } catch is CancellationError {
                return
            } catch { self.error = error.localizedDescription }
        }
    }
}
