import SwiftUI

extension EnvironmentValues {
    @Entry var dockHeaderMenu: AnyView? = nil
}

struct PanelHeader<Actions: View>: View {
    let title: LocalizedStringKey
    let icon: String
    @ViewBuilder var actions: () -> Actions
    @Environment(\.dockHeaderMenu) private var dockMenu

    var body: some View {
        HStack(spacing: 8) {
            let label = Label(title, systemImage: icon)
                .font(.subheadline.weight(.semibold))
                .lineLimit(1)
            if let dockMenu {
                label.contextMenu { dockMenu }
            } else {
                label
            }
            Spacer(minLength: 0)
            actions()
        }
        .padding(.horizontal, 12)
        .frame(minHeight: 42)
        .background(WorkbenchTheme.inset)
    }
}
