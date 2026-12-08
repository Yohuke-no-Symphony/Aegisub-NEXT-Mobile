import SwiftUI

struct WorkbenchToolbarButton: View {
    let title: LocalizedStringKey
    let icon: String
    let selected: Bool
    let role: ButtonRole?
    let action: () -> Void

    init(_ title: LocalizedStringKey, icon: String, selected: Bool = false, role: ButtonRole? = nil,
         action: @escaping () -> Void) {
        self.title = title
        self.icon = icon
        self.selected = selected
        self.role = role
        self.action = action
    }

    var body: some View {
        Button(title, systemImage: icon, role: role, action: action)
            .labelStyle(.iconOnly)
            .buttonStyle(WorkbenchToolbarButtonStyle(title: title, selected: selected))
            .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

private struct WorkbenchToolbarButtonStyle: ButtonStyle {
    let title: LocalizedStringKey
    let selected: Bool

    func makeBody(configuration: Configuration) -> some View {
        configuration.label.modifier(WorkbenchToolbarLabel(title: title, selected: selected,
                                                            destructive: configuration.role == .destructive,
                                                            pressed: configuration.isPressed))
    }
}

struct WorkbenchToolbarLabel: ViewModifier {
    let title: LocalizedStringKey
    var selected = false
    var destructive = false
    var pressed: Bool?
    var showsText = false

    @Environment(\.isEnabled) private var isEnabled
    private let design = WorkbenchDesign.shared

    func body(content: Content) -> some View {
        let size = design.metric("toolbarButtonSize")
        content
            .font(.system(size: design.metric("toolbarButtonIconSize"), weight: .medium))
            .foregroundStyle(destructive ? Color.red : selected ? WorkbenchTheme.accent : Color.secondary)
            .frame(width: showsText ? nil : size, height: size)
            .background(selected ? WorkbenchTheme.accent.opacity(design.metric("toolbarButtonSelectedOpacity")) : .clear,
                        in: .rect(cornerRadius: design.metric("toolbarButtonRadius")))
            .opacity(isEnabled ? 1 : design.metric("toolbarButtonDisabledOpacity"))
            .contentShape(Rectangle())
            .hoverEffect(.highlight)
            .accessibilityAddTraits(selected ? .isSelected : [])
            .modifier(ToolbarToolTipSource(label: title, isPressed: pressed))
    }
}
