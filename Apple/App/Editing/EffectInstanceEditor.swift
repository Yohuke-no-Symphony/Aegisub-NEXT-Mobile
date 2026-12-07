import SwiftUI

struct EffectInstanceEditor: View {
    let session: WorkbenchSession
    let clip: SceneTimelineClip
    let effect: SubtitleEffect

    @State private var start = ""
    @State private var end = ""
    @State private var enabled = true
    @State private var values: [String: String] = [:]
    @State private var draft: EffectScriptDraft?

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            VStack(alignment: .leading, spacing: 8) {
                ViewThatFits(in: .horizontal) {
                    HStack {
                        enabledControl
                        Spacer(minLength: 8)
                        instanceActions
                    }
                    VStack(alignment: .leading, spacing: 8) {
                        enabledControl
                        instanceActions
                    }
                }
                Divider()
                ViewThatFits(in: .horizontal) {
                    HStack(spacing: 10) {
                        timeField("片段内开始", text: $start)
                        timeField("片段内结束", text: $end)
                    }
                    VStack(alignment: .leading, spacing: 8) {
                        timeField("片段内开始", text: $start)
                        timeField("片段内结束", text: $end)
                    }
                }
            }
            .padding(10)
            .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 8))

            if !effect.parameters.isEmpty {
                VStack(alignment: .leading, spacing: 8) {
                    Text("脚本参数").font(.subheadline.weight(.semibold))
                    ForEach(effect.parameters) { parameter in
                        Divider()
                        parameterRow(parameter)
                    }
                }
                .padding(10)
                .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 8))
            }
            Button("应用参数", systemImage: "checkmark", action: update)
                .buttonStyle(.borderedProminent)
        }
        .font(.subheadline)
        .fullScreenCover(item: $draft) { draft in
            ResourceLibraryView(session: session, route: ResourceLibraryRoute(page: .effects, script: draft))
        }
        .onAppear(perform: restore)
        .onChange(of: effect) { _, _ in restore() }
    }

    private var enabledControl: some View {
        Toggle("启用", isOn: $enabled)
            .fixedSize()
    }

    private var instanceActions: some View {
        HStack(spacing: 6) {
            Button("预览", systemImage: "play") {
                session.seek(clip.start.seconds + effect.start.seconds - clip.animationOffset.seconds)
                if !session.media.isPlaying { session.media.togglePlay() }
            }
            .buttonStyle(.bordered)
            Menu {
                Button("查看脚本", systemImage: "doc.text") {
                    draft = EffectScriptDraft(title: effect.name, source: effect.source, mode: .readOnly)
                }
                Button("移除当前实例", systemImage: "trash", role: .destructive) {
                    session.removeEffect(effect, layerID: clip.id)
                }
            } label: {
                Label("片段特效", systemImage: "ellipsis.circle")
                    .labelStyle(.iconOnly)
                    .padding(5)
            }
        }
        .fixedSize()
    }

    private func timeField(_ key: LocalizedStringKey, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(key).font(.caption).foregroundStyle(.secondary)
            TextField(key, text: text)
                .font(.subheadline.monospacedDigit())
                .keyboardType(.numbersAndPunctuation)
                .textFieldStyle(.roundedBorder)
        }
        .frame(minWidth: 108, maxWidth: .infinity, alignment: .leading)
    }

    @ViewBuilder
    private func parameterRow(_ parameter: EffectParameter) -> some View {
        let text = Binding(get: { values[parameter.key] ?? parameter.value.display },
                           set: { values[parameter.key] = $0 })
        if case .boolean = parameter.value {
            Toggle(parameter.key, isOn: Binding(get: { text.wrappedValue == "true" },
                                                set: { text.wrappedValue = String($0) }))
        } else if parameter.kind == "COLOR" {
            ColorPicker(parameter.key, selection: Binding(get: { StyleColor.color(text.wrappedValue) },
                                                         set: { text.wrappedValue = StyleColor.hex($0) }))
        } else {
            ViewThatFits(in: .horizontal) {
                HStack(spacing: 12) {
                    Text(verbatim: parameter.key)
                        .fixedSize()
                    Spacer(minLength: 0)
                    parameterInput(parameter, text: text)
                        .frame(minWidth: 110, maxWidth: 220)
                }
                VStack(alignment: .leading, spacing: 4) {
                    Text(verbatim: parameter.key)
                    parameterInput(parameter, text: text)
                }
            }
        }
    }

    private func parameterInput(_ parameter: EffectParameter, text: Binding<String>) -> some View {
        TextField(parameter.key, text: text)
            .accessibilityLabel(Text(verbatim: parameter.key))
            .textFieldStyle(.roundedBorder)
            .autocorrectionDisabled()
            .textInputAutocapitalization(.never)
    }

    private func restore() {
        start = relativeDisplay(effect.start)
        end = relativeDisplay(effect.end)
        enabled = effect.isEnabled
        values = Dictionary(uniqueKeysWithValues: effect.parameters.map { ($0.key, $0.value.display) })
    }

    private func update() {
        guard let begin = MediaTimestamp.parse(start), let finish = MediaTimestamp.parse(end) else {
            session.errorMessage = "请输入有效的特效时间。"
            return
        }
        var parameters: [String: EngineScalar] = [:]
        for item in effect.parameters {
            let draft = values[item.key] ?? item.value.display
            if draft == item.value.display {
                parameters[item.key] = item.value
                continue
            }
            guard let value = item.value.replacingValue(with: draft) else {
                session.errorMessage = "特效参数 \(item.key) 的格式不正确。"
                return
            }
            parameters[item.key] = value
        }
        let nativeStart = start == relativeDisplay(effect.start) ? effect.start
            : MediaTimestamp(seconds: begin.seconds + clip.animationOffset.seconds)
        let nativeEnd = end == relativeDisplay(effect.end) ? effect.end
            : MediaTimestamp(seconds: finish.seconds + clip.animationOffset.seconds)
        session.updateEffect(layerID: clip.id, effect: effect, start: nativeStart, end: nativeEnd,
                             enabled: enabled, parameters: parameters)
    }

    private func relativeDisplay(_ time: MediaTimestamp) -> String {
        MediaTimestamp(seconds: time.seconds - clip.animationOffset.seconds).display
    }
}
