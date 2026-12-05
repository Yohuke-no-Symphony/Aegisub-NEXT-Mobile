import SwiftUI

struct CurrentStyleEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue
    let openLibrary: () -> Void
    let onSavePreset: () -> Void
    @State private var showFonts = false

    var body: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    VStack(alignment: .leading, spacing: 6) {
                        Label {
                            Text(verbatim: session.draftText(for: cue)).lineLimit(2)
                        } icon: {
                            Image(systemName: "captions.bubble")
                        }
                        .font(.subheadline.weight(.medium))
                        Text(verbatim: "\(cue.start.display) – \(cue.end.display)")
                            .font(.caption.monospacedDigit())
                            .foregroundStyle(.secondary)
                    }
                    group("字幕样式预设") {
                        Button(action: openLibrary) {
                            HStack {
                                if let preset = session.availableStyles.first(where: { $0.style == appearance }) {
                                    Text(verbatim: preset.name).lineLimit(1)
                                } else {
                                    Text("自定样式")
                                }
                                Spacer()
                                Image(systemName: "chevron.right").font(.caption)
                            }
                            .padding(.horizontal, 10)
                            .frame(minHeight: 36)
                            .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 6))
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel("样式库")
                        .accessibilityIdentifier("styles.openLibrary")
                    }
                    group("字体") {
                        ViewThatFits(in: .horizontal) {
                            HStack(spacing: 8) {
                                fontField.frame(minWidth: 150)
                                fontTraits
                            }
                            VStack(alignment: .leading, spacing: 6) {
                                fontField
                                fontTraits
                            }
                        }
                        fields {
                            number("字号", \.fontSize, fallback: 64, limits: 0.01...4096)
                            number("字距", \.letterSpacing, limits: -4096...4096)
                        }
                    }
                    group("填充与描边") {
                        fields {
                            colorWell("填充", \.colorHex, fallback: "#FFFFFF")
                            colorWell("描边", \.outlineColorHex, fallback: "#000000")
                        }
                        fields {
                            number("描边宽度", \.outlineWidth, fallback: 2, limits: 0...4096)
                            number("填充模糊", \.fillBlur, limits: 0...512)
                            number("描边模糊", \.outlineBlur, limits: 0...512)
                        }
                    }
                    group("阴影") {
                        colorWell("阴影颜色", \.shadowColorHex, fallback: "#00000099")
                        fields {
                            number("水平位移", \.shadowX, fallback: 2, limits: -1e9...1e9)
                            number("垂直位移", \.shadowY, fallback: 2, limits: -1e9...1e9)
                            number("阴影模糊", \.shadowBlur, fallback: 2, limits: 0...512)
                        }
                    }
                    group("布局与位置") { alignmentPicker }
                }
                .padding(12)
            }
            .scrollDismissesKeyboard(.interactively)
            Divider()
            ViewThatFits(in: .horizontal) {
                HStack { saveButton; Spacer(); applyButton }
                VStack(alignment: .leading, spacing: 4) { saveButton; applyButton }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .background(WorkbenchTheme.inset)
        }
        .font(.subheadline)
        .sheet(isPresented: $showFonts) {
            SubtitleFontPicker(family: appearance.fontFamily) {
                field(\.fontFamily, fallback: "sans-serif").wrappedValue = $0
            }
        }
    }

    private var appearance: SubtitleAppearance { session.styleDraft(for: cue) }

    private var changes: SubtitleAppearance {
        let current = cue.style ?? SubtitleAppearance()
        let draft = appearance
        func difference<Value: Equatable>(_ key: KeyPath<SubtitleAppearance, Value?>) -> Value? {
            draft[keyPath: key] != current[keyPath: key] ? draft[keyPath: key] : nil
        }
        let offsetChanged = draft.shadowX != current.shadowX || draft.shadowY != current.shadowY
        return SubtitleAppearance(
            fontFamily: difference(\.fontFamily), fontSize: difference(\.fontSize),
            bold: difference(\.bold), italic: difference(\.italic), underline: difference(\.underline),
            outlineWidth: difference(\.outlineWidth), colorHex: difference(\.colorHex),
            outlineColorHex: difference(\.outlineColorHex), position: difference(\.position),
            strikethrough: difference(\.strikethrough), letterSpacing: difference(\.letterSpacing),
            fillBlur: difference(\.fillBlur), outlineBlur: difference(\.outlineBlur),
            shadowX: offsetChanged ? draft.shadowX ?? 2 : nil,
            shadowY: offsetChanged ? draft.shadowY ?? 2 : nil,
            shadowBlur: difference(\.shadowBlur), shadowColorHex: difference(\.shadowColorHex)
        )
    }

    private var saveButton: some View {
        Button("存入样式库", systemImage: "square.and.arrow.down") {
            if changes == SubtitleAppearance() || session.setStyle(changes, cue: cue) {
                onSavePreset()
            }
        }
        .buttonStyle(.bordered)
        .accessibilityIdentifier("styles.savePreset")
    }

    private var applyButton: some View {
        Button("应用当前样式") { session.setStyle(changes, cue: cue) }
            .buttonStyle(.borderedProminent)
            .disabled(changes == SubtitleAppearance())
            .accessibilityIdentifier("styles.applyCurrent")
    }

    private var fontField: some View {
        HStack(spacing: 6) {
            TextField("字体", text: field(\.fontFamily, fallback: "sans-serif"))
                .textFieldStyle(.roundedBorder)
                .autocorrectionDisabled()
                .textInputAutocapitalization(.never)
            Button("搜索字体", systemImage: "magnifyingglass") { showFonts = true }
                .labelStyle(.iconOnly)
                .frame(minWidth: 32, minHeight: 34)
        }
    }

    private var fontTraits: some View {
        HStack(spacing: 4) {
            trait("粗体", symbol: "bold", key: \.bold)
            trait("斜体", symbol: "italic", key: \.italic)
            trait("下划线", symbol: "underline", key: \.underline)
            trait("删除线", symbol: "strikethrough", key: \.strikethrough)
        }
    }

    private func trait(_ label: LocalizedStringKey, symbol: String,
                       key: WritableKeyPath<SubtitleAppearance, Bool?>) -> some View {
        let value = field(key, fallback: false)
        return Toggle(isOn: value) {
            Label(label, systemImage: symbol)
                .labelStyle(.iconOnly)
                .frame(minWidth: 18, minHeight: 25)
        }
        .toggleStyle(.button)
    }

    private func group<Content: View>(_ title: LocalizedStringKey,
                                      @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.subheadline.weight(.semibold)).accessibilityAddTraits(.isHeader)
            Divider()
            content()
        }
    }

    private func fields<Content: View>(@ViewBuilder content: () -> Content) -> some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 120), spacing: 10, alignment: .topLeading)],
                  alignment: .leading, spacing: 8, content: content)
    }

    private func number(_ label: LocalizedStringKey, _ key: WritableKeyPath<SubtitleAppearance, Double?>,
                        fallback: Double = 0, limits: ClosedRange<Double>) -> some View {
        let target = field(key, fallback: fallback)
        return VStack(alignment: .leading, spacing: 4) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            TextField(label, value: Binding(get: { target.wrappedValue }, set: {
                if $0.isFinite { target.wrappedValue = min(limits.upperBound, max(limits.lowerBound, $0)) }
            }), format: .number.precision(.fractionLength(0...4)))
            .keyboardType(.numbersAndPunctuation)
            .textFieldStyle(.roundedBorder)
            .monospacedDigit()
        }
    }

    private func colorWell(_ label: LocalizedStringKey, _ key: WritableKeyPath<SubtitleAppearance, String?>,
                           fallback: String) -> some View {
        let target = field(key, fallback: fallback)
        return ColorPicker(label, selection: Binding(
            get: { StyleColor.color(target.wrappedValue) },
            set: { target.wrappedValue = StyleColor.hex($0) }
        ))
        .padding(.horizontal, 8)
        .frame(minHeight: 36)
        .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 6))
    }

    private var alignmentPicker: some View {
        let options: [(value: String, title: LocalizedStringKey, symbol: String)] = [
            ("TOP_LEFT", "左上", "arrow.up.left"), ("TOP_CENTER", "上方", "arrow.up"), ("TOP_RIGHT", "右上", "arrow.up.right"),
            ("MIDDLE_LEFT", "左中", "arrow.left"), ("MIDDLE_CENTER", "居中", "circle"), ("MIDDLE_RIGHT", "右中", "arrow.right"),
            ("BOTTOM_LEFT", "左下", "arrow.down.left"), ("BOTTOM_CENTER", "下方", "arrow.down"),
            ("BOTTOM_RIGHT", "右下", "arrow.down.right")
        ]
        let selection = field(\.position, fallback: "BOTTOM_CENTER")
        return HStack(spacing: 12) {
            Grid(horizontalSpacing: 2, verticalSpacing: 2) {
                ForEach(0..<3) { row in
                    GridRow {
                        ForEach(0..<3) { column in
                            let item = options[row * 3 + column]
                            let active = item.value == selection.wrappedValue
                            Button { selection.wrappedValue = item.value } label: {
                                Image(systemName: item.symbol)
                                    .frame(width: 34, height: 32)
                                    .foregroundStyle(active ? WorkbenchTheme.accent : .primary)
                                    .background(active ? WorkbenchTheme.accent.opacity(0.18) : WorkbenchTheme.inset,
                                                in: .rect(cornerRadius: 4))
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(Text(item.title))
                            .accessibilityAddTraits(active ? .isSelected : [])
                        }
                    }
                }
            }
            if let current = options.first(where: { $0.value == selection.wrappedValue }) {
                Text(current.title).foregroundStyle(.secondary)
            }
        }
    }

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
}
