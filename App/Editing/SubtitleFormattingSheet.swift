import SwiftUI

struct SubtitleFormattingSheet: View {
    @Environment(\.dismiss) private var dismiss
    @State private var changes = SubtitleAppearance()
    let style: SubtitleAppearance
    let includeTypesetting: Bool
    let apply: (SubtitleAppearance?) -> Void

    var body: some View {
        NavigationStack {
            Form {
                if includeTypesetting {
                    Section("文字") {
                        numeric("字号", \.fontSize, fallback: 64)
                        numeric("字距", \.letterSpacing)
                    }
                }
                Section("填充") {
                    color("填充颜色", \.colorHex, fallback: "#FFFFFF")
                    numeric("填充模糊", \.fillBlur)
                }
                Section("描边") {
                    color("描边颜色", \.outlineColorHex, fallback: "#000000")
                    numeric("描边宽度", \.outlineWidth)
                    numeric("描边模糊", \.outlineBlur)
                }
                Section("阴影") {
                    color("阴影颜色", \.shadowColorHex, fallback: "#00000000")
                    numeric("水平位移", \.shadowX)
                    numeric("垂直位移", \.shadowY)
                    numeric("阴影模糊", \.shadowBlur)
                }
            }
            .navigationTitle("文字格式")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("应用") {
                        if changes.shadowX != nil || changes.shadowY != nil, includeTypesetting {
                            changes.shadowX = changes.shadowX ?? style.shadowX ?? 0
                            changes.shadowY = changes.shadowY ?? style.shadowY ?? 0
                        }
                        apply(changes)
                        dismiss()
                    }
                    .disabled(changes == SubtitleAppearance())
                }
            }
        }
    }

    private func color(_ title: LocalizedStringKey, _ key: WritableKeyPath<SubtitleAppearance, String?>,
                       fallback: String) -> some View {
        ColorPicker(title, selection: Binding(
            get: { StyleColor.color(changes[keyPath: key] ?? style[keyPath: key] ?? fallback) },
            set: { changes[keyPath: key] = StyleColor.hex($0) }
        ))
    }

    private func numeric(_ title: LocalizedStringKey, _ key: WritableKeyPath<SubtitleAppearance, Double?>,
                         fallback: Double = 0) -> some View {
        LabeledContent(title) {
            TextField(title, value: Binding(
                get: { changes[keyPath: key] ?? style[keyPath: key] ?? fallback },
                set: { changes[keyPath: key] = $0 }
            ), format: .number)
            .multilineTextAlignment(.trailing)
            .keyboardType(.numbersAndPunctuation)
        }
    }
}
