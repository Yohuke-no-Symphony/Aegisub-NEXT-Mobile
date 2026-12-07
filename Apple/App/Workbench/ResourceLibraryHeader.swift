import SwiftUI

struct ResourceLibraryHeader<Actions: View>: View {
    let title: LocalizedStringKey
    let back: Bool
    let close: () -> Void
    let actions: () -> Actions
    @State private var windowControlsInsets = EdgeInsets()
    private let design = WorkbenchDesign.shared

    init(_ title: LocalizedStringKey, back: Bool, close: @escaping () -> Void, @ViewBuilder actions: @escaping () -> Actions) {
        self.title = title
        self.back = back
        self.close = close
        self.actions = actions
    }

    var body: some View {
        ZStack {
            Text(title).font(.headline).accessibilityAddTraits(.isHeader)
                .padding(.horizontal, 92)
            HStack {
                Button(action: close) {
                    Group {
                        if back {
                            Label("返回", systemImage: "chevron.left").labelStyle(.iconOnly)
                                .foregroundStyle(design.color("formForeground"))
                        } else {
                            Text("关闭").foregroundStyle(WorkbenchTheme.accent)
                        }
                    }
                    .padding(.horizontal, 8)
                    .frame(minWidth: 42, minHeight: design.metric("libraryHeaderHeight"))
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityIdentifier(back ? "library.back" : "library.close")
                Spacer()
                actions()
            }
            .padding(.horizontal, design.metric("librarySpacing"))
            .padding(windowControlsInsets)
        }
        .frame(minHeight: design.metric("libraryHeaderHeight"))
        .frame(maxWidth: .infinity)
        .background {
            if UIDevice.current.userInterfaceIdiom == .pad {
                WindowControlsInsetsReader(insets: $windowControlsInsets, windowContentHeight: .constant(nil))
                    .accessibilityHidden(true)
            }
        }
        .background(WorkbenchTheme.panel)
        .overlay(alignment: .bottom) { Divider().overlay(WorkbenchTheme.separator) }
    }
}

@MainActor
enum EffectLibraryText {
    static func localized(_ message: String) -> String {
        String(localized: String.LocalizationValue(message), locale: MobileSettings.shared.locale)
    }
}

extension ResourceLibraryHeader where Actions == EmptyView {
    init(_ title: LocalizedStringKey, back: Bool, close: @escaping () -> Void) {
        self.init(title, back: back, close: close) { EmptyView() }
    }
}
