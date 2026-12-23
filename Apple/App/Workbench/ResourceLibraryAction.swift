import SwiftUI

struct ResourceLibraryAction: View {
    let title: LocalizedStringKey
    let fillsWidth: Bool
    let wide: Bool
    let prominent: Bool
    @Environment(\.isEnabled) private var isEnabled
    let action: () -> Void
    private let design = WorkbenchDesign.shared

    init(_ title: LocalizedStringKey, fillsWidth: Bool = false, wide: Bool = false,
         prominent: Bool = false, action: @escaping () -> Void) {
        self.title = title
        self.fillsWidth = fillsWidth
        self.wide = wide
        self.prominent = prominent
        self.action = action
    }

    var body: some View {
        Button(action: action) {
            Text(title)
                .font(.subheadline.weight(.medium))
                .padding(.horizontal, design.metric("librarySpacing"))
                .frame(minWidth: design.metric(wide ? "libraryPresetActionWidth" : "libraryActionWidth"),
                       maxWidth: fillsWidth ? .infinity : nil, minHeight: 38)
                .background(prominent ? WorkbenchTheme.accent : WorkbenchTheme.panel, in: .rect(cornerRadius: design.metric("libraryRadius")))
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .foregroundStyle(prominent ? Color.white : WorkbenchTheme.accent)
        .opacity(isEnabled ? 1 : 0.5)
    }
}
