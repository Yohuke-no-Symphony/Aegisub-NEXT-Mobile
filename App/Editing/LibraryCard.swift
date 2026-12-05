import SwiftUI

struct LibraryCard<Preview: View>: View {
    let title: String
    let detail: String
    let selected: Bool
    let action: () -> Void
    @ViewBuilder var preview: () -> Preview

    var body: some View {
        Button(action: action) {
            VStack(alignment: .leading, spacing: 4) {
                preview()
                    .frame(maxWidth: .infinity, minHeight: 46)
                    .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 6))
                Text(title).font(.subheadline.weight(.semibold)).lineLimit(1)
                if !detail.isEmpty {
                    Text(detail).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
            }
            .padding(8)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(selected ? WorkbenchTheme.accent.opacity(0.12) : WorkbenchTheme.panel,
                        in: .rect(cornerRadius: 9))
            .overlay(RoundedRectangle(cornerRadius: 9)
                .strokeBorder(selected ? WorkbenchTheme.accent : WorkbenchTheme.separator))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}
