import SwiftUI

struct EffectScriptPreview: View {
    let directory: URL
    let source: String
    let styles: [SubtitleStylePreset]
    let showDiagnostic: (EffectScriptDiagnostic) -> Void
    @Environment(\.scenePhase) private var scenePhase
    @State private var engine = EffectScriptEditingSession()
    @State private var text = String(localized: "示例字幕", locale: MobileSettings.shared.locale)
    @State private var durationText = "1"
    @State private var styleID = ""
    @State private var overrides: [String: String] = [:]
    @State private var result: EffectScriptPreviewPreparation?
    @State private var problem: String?
    @State private var frame: CGImage?
    @State private var position = 0.0
    @State private var seekRevision = 0
    @State private var playing = false
    @State private var repeatPlayback = true
    @State private var preparing = false
    private let design = WorkbenchDesign.shared

    private struct Playback: Hashable {
        var id: String?
        var playing: Bool
        var repeatPlayback: Bool
        var seekRevision: Int
        var duration: Double
    }

    var body: some View {
        VStack(alignment: .leading, spacing: design.metric("librarySpacing")) {
            Text("预览").font(.headline).accessibilityAddTraits(.isHeader)
            previewFields
            canvas
            controls
            if let diagnostic = result?.diagnostic {
                VStack(alignment: .leading, spacing: 4) {
                    Text(verbatim: EffectLibraryText.localized(diagnostic.message)).foregroundStyle(WorkbenchTheme.warning)
                    if diagnostic.line > 0 {
                        Button("定位错误") { showDiagnostic(diagnostic) }
                            .buttonStyle(.bordered)
                    }
                }
            }
            if let problem { Text(verbatim: EffectLibraryText.localized(problem)).foregroundStyle(WorkbenchTheme.warning) }
            if let parameters = result?.parameters, !parameters.isEmpty {
                Divider()
                Text("脚本参数").font(.headline).accessibilityAddTraits(.isHeader)
                ForEach(parameters) { parameterRow($0) }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("library.preview")
        .task(id: input) { await prepare(input) }
        .task(id: playback) { await render(playback) }
        .onChange(of: scenePhase) { if scenePhase != .active { playing = false } }
        .onChange(of: styles.map(\.id)) { if !styles.contains(where: { $0.id == styleID }) { styleID = "" } }
    }

    private var previewFields: some View {
        VStack(alignment: .leading, spacing: 8) {
            ViewThatFits(in: .horizontal) {
                HStack(alignment: .top, spacing: 8) { sampleField; durationField.frame(width: 110) }
                VStack(alignment: .leading, spacing: 8) { sampleField; durationField }
            }
            Picker("预览样式", selection: $styleID) {
                Text("默认样式").tag("")
                ForEach(styles) { row in Text(verbatim: row.name).tag(row.id) }
            }
            .pickerStyle(.menu)
        }
    }

    private var sampleField: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("预览文字").font(.caption).foregroundStyle(.secondary)
            TextField("预览文字", text: $text)
                .textFieldStyle(.roundedBorder)
        }
    }

    private var durationField: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("时长（秒）").font(.caption).foregroundStyle(.secondary)
            TextField("时长（秒）", text: $durationText)
                .textFieldStyle(.roundedBorder)
                .keyboardType(.numbersAndPunctuation)
        }
    }

    private var canvas: some View {
        Color(white: 0.25)
            .aspectRatio(16.0 / 9.0, contentMode: .fit)
            .overlay {
                if let frame {
                    Image(decorative: frame, scale: 1)
                        .resizable()
                        .scaledToFit()
                }
            }
            .clipShape(.rect(cornerRadius: design.metric("libraryRadius")))
            .accessibilityElement(children: .ignore)
            .accessibilityLabel("预览画面")
            .accessibilityIdentifier("library.preview.frame")
    }

    private var controls: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack {
                Button(playing ? "暂停" : "播放", systemImage: playing ? "pause" : "play") {
                    if !playing, position >= duration { position = 0 }
                    playing.toggle()
                }
                .buttonStyle(.bordered)
                .accessibilityIdentifier("library.preview.play")
                .disabled(result?.id == nil)
                Spacer(minLength: 0)
                Toggle("循环", isOn: $repeatPlayback).fixedSize()
            }
            Slider(value: Binding(
                get: { min(position, duration) },
                set: {
                    position = $0
                    seekRevision &+= 1
                }
            ), in: 0...max(0.001, duration))
            .accessibilityLabel("预览位置")
            .accessibilityIdentifier("library.preview.position")
            .disabled(result?.id == nil)
        }
    }

    @ViewBuilder
    private func parameterRow(_ parameter: EffectScriptPreviewParameter) -> some View {
        let current = Binding(
            get: { overrides[parameter.name] ?? parameter.defaultValue },
            set: { overrides[parameter.name] = $0 }
        )
        if !parameter.options.isEmpty {
            Picker(parameter.title, selection: current) {
                ForEach(parameter.options, id: \.self) { choice in
                    Text(verbatim: choice.label).tag(choice.value)
                }
            }
            .pickerStyle(.menu)
        } else if parameter.kind == "boolean" {
            Toggle(isOn: Binding(get: { current.wrappedValue == "true" }, set: {
                current.wrappedValue = $0 ? "true" : "false"
            })) { Text(verbatim: parameter.title) }
        } else {
            VStack(alignment: .leading, spacing: 4) {
                Text(verbatim: parameter.title).font(.caption).foregroundStyle(.secondary)
                HStack {
                    if parameter.kind == "string" {
                        TextField(parameter.title, text: stringField(current))
                            .textFieldStyle(.roundedBorder)
                    } else {
                        TextField(parameter.title, text: current)
                            .textFieldStyle(.roundedBorder)
                            .font(.body.monospaced())
                            .autocorrectionDisabled()
                            .textInputAutocapitalization(.never)
                    }
                    if !parameter.suggestions.isEmpty {
                        Menu("建议值") {
                            ForEach(parameter.suggestions, id: \.self) { choice in
                                Button { current.wrappedValue = choice.value } label: { Text(verbatim: choice.label) }
                            }
                        }
                    }
                }
            }
        }
    }

    private func stringField(_ literal: Binding<String>) -> Binding<String> {
        Binding {
            (try? JSONDecoder().decode(String.self, from: Data(literal.wrappedValue.utf8))) ?? literal.wrappedValue
        } set: { value in
            if let encoded = try? JSONEncoder().encode(value) {
                literal.wrappedValue = String(decoding: encoded, as: UTF8.self)
            }
        }
    }

    private var duration: Double {
        let input = durationText.trimmingCharacters(in: .whitespacesAndNewlines)
        let value = Double(input) ?? Double(input.replacingOccurrences(of: ",", with: ".")) ?? 0
        return (0.001...86_400).contains(value) ? value : 0
    }

    private var input: EffectScriptPreviewInput {
        EffectScriptPreviewInput(source: source, text: text, duration: MediaTimestamp(seconds: duration),
                                 styleId: styleID.isEmpty ? nil : styleID, parameters: overrides)
    }

    private var playback: Playback {
        Playback(id: preparing ? nil : result?.id, playing: playing, repeatPlayback: repeatPlayback, seekRevision: seekRevision,
                 duration: duration)
    }

    private func prepare(_ current: EffectScriptPreviewInput) async {
        problem = nil
        frame = nil
        if current.duration.seconds == 0 || current.source.isEmpty {
            result = nil
            preparing = false
            if current.duration.seconds == 0 {
                problem = "预览时长须在 0.001 到 86400 秒之间。"
            }
            return
        }
        preparing = true
        do {
            try await Task.sleep(for: .milliseconds(200))
            let prepared = try await engine.prepare(current, library: directory)
            try Task.checkCancellation()
            result = prepared
            position = min(position, current.duration.seconds)
            preparing = false
        } catch is CancellationError {
            return
        } catch {
            guard !Task.isCancelled else { return }
            result = nil
            problem = error.localizedDescription
            preparing = false
        }
    }

    private func render(_ request: Playback) async {
        guard let id = request.id, request.duration >= 0.001 else { return }
        let initialPosition = min(position, request.duration)
        let start = ContinuousClock.now
        let width = 640
        let height = 360
        do {
            repeat {
                try Task.checkCancellation()
                let elapsed = start.duration(to: .now).components
                let seconds = Double(elapsed.seconds) + Double(elapsed.attoseconds) / 1e18
                var next = request.playing ? initialPosition + seconds : initialPosition
                if next >= request.duration {
                    next = request.playing && request.repeatPlayback
                        ? next.truncatingRemainder(dividingBy: request.duration)
                        : request.duration
                }
                let sample = min(next, request.duration - 0.000001)
                let overlay = try await engine.render(id, time: sample, width: width, height: height)
                try Task.checkCancellation()
                guard !preparing else { return }
                frame = overlay
                position = next
                if !request.playing { return }
                if next >= request.duration {
                    playing = false
                    return
                }
                try await Task.sleep(for: .milliseconds(42))
            } while !Task.isCancelled
        } catch is CancellationError {
            return
        } catch {
            guard !Task.isCancelled, !preparing else { return }
            playing = false
            problem = error.localizedDescription
        }
    }
}
