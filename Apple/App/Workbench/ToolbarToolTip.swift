import SwiftUI

private struct ToolbarToolTip: PreferenceKey {
    let label: LocalizedStringKey
    let bounds: Anchor<CGRect>
    let touchLocation: CGPoint?

    static var defaultValue: Self? { nil }

    static func reduce(value: inout Self?, nextValue: () -> Self?) {
        if let next = nextValue() {
            value = next
        }
    }
}

struct ToolbarToolTipSource: ViewModifier {
    let label: LocalizedStringKey
    var isPressed: Bool? = nil

    @State private var hovered = false
    @GestureState private var touchLocation: CGPoint?

    func body(content: Content) -> some View {
        content
            .contentShape(Rectangle())
            .onHover { hovered = $0 }
            .simultaneousGesture(SpatialEventGesture().updating($touchLocation) { events, location, _ in
                location = events.first { $0.phase == .active }?.location
            }, isEnabled: isPressed == nil)
            .anchorPreference(key: ToolbarToolTip.self, value: .bounds) { bounds in
                hovered || (isPressed ?? (touchLocation != nil))
                    ? ToolbarToolTip(label: label, bounds: bounds, touchLocation: touchLocation)
                    : nil
            }
    }
}

struct ToolbarToolTipOverlay: ViewModifier {
    func body(content: Content) -> some View {
        content.overlayPreferenceValue(ToolbarToolTip.self) { tip in
            if let tip {
                GeometryReader { proxy in
                    let button = proxy[tip.bounds]
                    let panel = proxy.size
                    let localBounds = CGRect(origin: .zero, size: button.size)
                    if tip.touchLocation.map(localBounds.contains) ?? true {
                        Text(tip.label)
                            .font(.caption.weight(.medium))
                            .fixedSize(horizontal: false, vertical: true)
                            .padding(.horizontal, 8)
                            .padding(.vertical, 5)
                            .background(WorkbenchTheme.panel, in: .rect(cornerRadius: 6))
                            .overlay { RoundedRectangle(cornerRadius: 6).strokeBorder(WorkbenchTheme.separator) }
                            .shadow(color: .black.opacity(0.18), radius: 3, y: 1)
                            .visualEffect { effect, bubble in
                                let x = button.midX - bubble.size.width / 2
                                let y = button.minY - bubble.size.height - WorkbenchDesign.shared.metric("toolbarToolTipGap")
                                return effect.offset(x: max(0, min(x, panel.width - bubble.size.width)), y: max(0, y))
                            }
                    }
                }
                .allowsHitTesting(false)
                .accessibilityHidden(true)
            }
        }
    }
}
