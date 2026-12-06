import SwiftUI

struct DockDivider: View {
    let axis: DockAxis
    let available: CGFloat
    let baseline: CGFloat
    let minimum: CGFloat
    let preview: (CGFloat?) -> Void
    let resize: (Double) -> Void

    @GestureState private var delta: CGFloat = 0

    var horizontal: Bool { axis == .horizontal }

    var body: some View {
        let hitSize = WorkbenchDesign.shared.metric("dockDividerSize")
        Capsule()
            .fill(delta == 0 ? WorkbenchTheme.separator : WorkbenchTheme.accent)
            .frame(width: horizontal ? 3 : 34, height: horizontal ? 34 : 3)
            .frame(width: horizontal ? hitSize : nil, height: horizontal ? nil : hitSize)
            .frame(maxWidth: horizontal ? nil : .infinity, maxHeight: horizontal ? .infinity : nil)
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 1, coordinateSpace: .global)
                    .updating($delta) { value, state, _ in
                        state = horizontal ? value.translation.width : value.translation.height
                    }
                    .onChanged { value in
                        preview(horizontal ? value.translation.width : value.translation.height)
                    }
                    .onEnded { value in
                        let amount = horizontal ? value.translation.width : value.translation.height
                        move(by: amount)
                        preview(nil)
                    }
            )
            .onChange(of: delta) { _, offset in if offset == 0 { preview(nil) } }
            .accessibilityLabel("调整分隔条")
            .accessibilityAdjustableAction { direction in
                move(by: available * (direction == .increment ? 0.05 : -0.05))
            }
    }

    private func move(by amount: CGFloat) {
        guard available > 0 else { return }
        let size = min(available - minimum, max(minimum, baseline + amount))
        resize(Double(size / available))
    }
}
