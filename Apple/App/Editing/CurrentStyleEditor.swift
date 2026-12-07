import SwiftUI

struct CurrentStyleEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue
    let openLibrary: () -> Void
    let onSavePreset: () -> Void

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
                    SubtitleStyleFields(appearance: Binding(
                        get: { appearance },
                        set: { session.setStyleDraft($0, for: cue) }
                    ))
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
    }

    private var appearance: SubtitleAppearance { session.styleDraft(for: cue) }

    private var changes: SubtitleAppearance {
        appearance.changes(from: cue.style ?? SubtitleAppearance())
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

    private func group<Content: View>(_ title: LocalizedStringKey,
                                      @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.subheadline.weight(.semibold)).accessibilityAddTraits(.isHeader)
            Divider()
            content()
        }
    }
}
