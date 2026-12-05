import SwiftUI

struct EffectInstanceEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue
    let effect: SubtitleEffect

    @State private var start = ""
    @State private var end = ""
    @State private var enabled = true
    @State private var values: [String: String] = [:]
    @State private var draft: EffectScriptDraft?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 9) {
                Toggle("启用", isOn: $enabled)
                HStack(spacing: 8) {
                    field("开始时间", text: $start)
                    field("结束时间", text: $end)
                }
                ForEach(effect.parameters) { parameter in
                    field(LocalizedStringKey(parameter.key), text: Binding(
                        get: { values[parameter.key] ?? parameter.value.display },
                        set: { values[parameter.key] = $0 }
                    ))
                }
                HStack {
                    Button("应用参数", action: update)
                        .buttonStyle(.borderedProminent)
                    Button("预览", systemImage: "play") {
                        session.seek(cue.start.seconds + effect.start.seconds)
                        if !session.media.isPlaying { session.media.togglePlay() }
                    }
                    .buttonStyle(.bordered)
                }
                Button("查看脚本", systemImage: "doc.text") {
                    draft = EffectScriptDraft(title: effect.name, source: effect.source)
                }
                Button("移除当前实例", systemImage: "trash", role: .destructive) {
                    session.removeEffect(effect, cue: cue)
                }
            }
            .font(.subheadline)
            .padding(9)
        }
        .sheet(item: $draft) { draft in
            EffectScriptEditor(session: session, draft: draft)
        }
        .onAppear(perform: restore)
        .onChange(of: effect) { _, _ in restore() }
    }

    private func field(_ key: LocalizedStringKey, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(key).font(.caption).foregroundStyle(.secondary)
            TextField(key, text: text)
                .textFieldStyle(.roundedBorder)
                .autocorrectionDisabled()
                .textInputAutocapitalization(.never)
        }
    }

    private func restore() {
        start = effect.start.display
        end = effect.end.display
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
            guard let value = item.value.replacingValue(with: values[item.key] ?? item.value.display) else {
                session.errorMessage = "特效参数 \(item.key) 的格式不正确。"
                return
            }
            parameters[item.key] = value
        }
        session.updateEffect(cue: cue, effect: effect, start: begin, end: finish,
                             enabled: enabled, parameters: parameters)
    }
}
