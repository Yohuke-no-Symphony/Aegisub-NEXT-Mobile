import SwiftUI

struct WorkbenchToolbarButton: View {
    let title: LocalizedStringKey
    let icon: String
    let selected: Bool
    let action: () -> Void

    init(_ title: LocalizedStringKey, icon: String, selected: Bool = false, action: @escaping () -> Void) {
        self.title = title
        self.icon = icon
        self.selected = selected
        self.action = action
    }

    var body: some View {
        Button(title, systemImage: icon, action: action)
            .labelStyle(.iconOnly)
            .buttonStyle(WorkbenchToolbarButtonStyle(title: title, selected: selected))
            .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

private struct WorkbenchToolbarButtonStyle: ButtonStyle {
    let title: LocalizedStringKey
    let selected: Bool

    @Environment(\.isEnabled) private var isEnabled
    private let design = WorkbenchDesign.shared

    func makeBody(configuration: Configuration) -> some View {
        let size = design.metric("toolbarButtonSize")
        configuration.label
            .font(.system(size: design.metric("toolbarButtonIconSize"), weight: .medium))
            .foregroundStyle(selected ? WorkbenchTheme.accent : Color.secondary)
            .frame(width: size, height: size)
            .background(selected ? WorkbenchTheme.accent.opacity(design.metric("toolbarButtonSelectedOpacity")) : .clear,
                        in: .rect(cornerRadius: design.metric("toolbarButtonRadius")))
            .opacity(isEnabled ? 1 : design.metric("toolbarButtonDisabledOpacity"))
            .contentShape(Rectangle())
            .hoverEffect(.highlight)
            .modifier(ToolbarToolTipSource(label: title, isPressed: configuration.isPressed))
    }
}
