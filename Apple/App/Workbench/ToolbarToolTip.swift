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
    private let tracksTouch: Bool

    @State private var hovered = false
    @GestureState private var touchLocation: CGPoint?

    init(label: LocalizedStringKey, tracksTouch: Bool = true) {
        self.label = label
        self.tracksTouch = tracksTouch
    }

    func body(content: Content) -> some View {
        content
            .contentShape(Rectangle())
            .onHover { hovered = $0 }
            .simultaneousGesture(SpatialEventGesture().updating($touchLocation) { events, location, _ in
                location = events.first { $0.phase == .active }?.location
            }, isEnabled: tracksTouch)
            .anchorPreference(key: ToolbarToolTip.self, value: .bounds) { bounds in
                hovered || touchLocation != nil
                    ? ToolbarToolTip(label: label, bounds: bounds, touchLocation: touchLocation)
                    : nil
            }
    }
}

struct ToolbarToolTipOverlay: ViewModifier {
    enum Placement {
        case above, below, trailing
    }

    let placement: Placement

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
                            .background(.regularMaterial, in: .rect(cornerRadius: 6))
                            .shadow(color: .black.opacity(0.18), radius: 3, y: 1)
                            .visualEffect { effect, bubble in
                                let x = placement == .trailing ? button.maxX + 6 : button.midX - bubble.size.width / 2
                                let y = switch placement {
                                case .above: button.minY - bubble.size.height - 8
                                case .below: button.maxY + 8
                                case .trailing: max(0, min(button.midY - bubble.size.height / 2, panel.height - bubble.size.height))
                                }
                                return effect.offset(x: max(0, min(x, panel.width - bubble.size.width)),
                                                     y: y)
                            }
                    }
                }
                .allowsHitTesting(false)
                .accessibilityHidden(true)
            }
        }
    }
}
