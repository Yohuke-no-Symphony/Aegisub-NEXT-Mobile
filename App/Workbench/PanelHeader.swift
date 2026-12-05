import SwiftUI

struct PanelHeader<Actions: View>: View {
    let title: LocalizedStringKey
    let icon: String
    @ViewBuilder var actions: () -> Actions

    var body: some View {
        HStack(spacing: 8) {
            Label(title, systemImage: icon)
                .font(.subheadline.weight(.semibold))
                .lineLimit(1)
            Spacer(minLength: 0)
            actions()
        }
        .padding(.horizontal, 12)
        .frame(minHeight: 42)
        .background(WorkbenchTheme.inset)
    }
}
