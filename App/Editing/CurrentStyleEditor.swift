import SwiftUI

struct CurrentStyleEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue
    let onSavePreset: () -> Void

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    Text("当前样式").font(.subheadline.weight(.semibold))
                    Spacer()
                    Button("存入样式库") {
                        if appearance != cue.style { session.setStyle(appearance, cue: cue) }
                        onSavePreset()
                    }
                    .font(.caption)
                    .buttonStyle(.bordered)
                }
                Text(cue.text).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                TextField("字体", text: field(\.fontFamily, fallback: "HelveticaNeue"))
                    .textFieldStyle(.roundedBorder)
                    .autocorrectionDisabled()
                let size = field(\.fontSize, fallback: 64)
                Stepper("字号 \(size.wrappedValue, specifier: "%g")", value: size, in: 10...200, step: 1)
                HStack {
                    ColorPicker("填充", selection: color(\.colorHex, fallback: "#FFFFFF"), supportsOpacity: false)
                    ColorPicker("描边", selection: color(\.outlineColorHex, fallback: "#111016"), supportsOpacity: false)
                }
                let width = field(\.outlineWidth, fallback: 2)
                Stepper("描边宽度 \(width.wrappedValue, specifier: "%.1f")", value: width, in: 0...25, step: 0.5)
                Picker("位置", selection: field(\.position, fallback: "BOTTOM_CENTER")) {
                    Text("左上").tag("TOP_LEFT")
                    Text("上方").tag("TOP_CENTER")
                    Text("右上").tag("TOP_RIGHT")
                    Text("左中").tag("MIDDLE_LEFT")
                    Text("居中").tag("MIDDLE_CENTER")
                    Text("右中").tag("MIDDLE_RIGHT")
                    Text("左下").tag("BOTTOM_LEFT")
                    Text("下方").tag("BOTTOM_CENTER")
                    Text("右下").tag("BOTTOM_RIGHT")
                }
                .pickerStyle(.menu)
                .frame(maxWidth: .infinity, alignment: .leading)
                Toggle("粗体", isOn: field(\.bold, fallback: true))
                Toggle("斜体", isOn: field(\.italic, fallback: false))
                Toggle("下划线", isOn: field(\.underline, fallback: false))
                Button("应用当前样式") { session.setStyle(appearance, cue: cue) }
                    .buttonStyle(.borderedProminent)
                    .disabled(appearance == cue.style)
            }
            .font(.subheadline)
            .padding(10)
        }
    }

    private var appearance: SubtitleAppearance { session.styleDraft(for: cue) }

    private func field<Value>(_ key: WritableKeyPath<SubtitleAppearance, Value?>,
                              fallback: Value) -> Binding<Value> {
        Binding {
            appearance[keyPath: key] ?? fallback
        } set: { input in
            var next = appearance
            next[keyPath: key] = input
            session.setStyleDraft(next, for: cue)
        }
    }

    private func color(_ key: WritableKeyPath<SubtitleAppearance, String?>,
                       fallback: String) -> Binding<Color> {
        let target = field(key, fallback: fallback)
        return Binding {
            StyleColor.color(target.wrappedValue)
        } set: { value in
            target.wrappedValue = StyleColor.hex(value)
        }
    }
}
