import SwiftUI

extension View {
    @ViewBuilder
    func parityBounds(_ identifier: String, windowSafeArea: Bool = false) -> some View {
        #if DEBUG
        if ProcessInfo.processInfo.arguments.contains("--parity-ui-testing") {
            background(WorkbenchParityBounds(identifier: identifier, windowSafeArea: windowSafeArea))
        } else {
            self
        }
        #else
        self
        #endif
    }
}

#if DEBUG
private struct WorkbenchParityBounds: UIViewRepresentable {
    let identifier: String
    let windowSafeArea: Bool

    func makeUIView(context: Context) -> WorkbenchParityBoundsView {
        let view = WorkbenchParityBoundsView()
        view.isUserInteractionEnabled = false
        view.isAccessibilityElement = true
        updateUIView(view, context: context)
        return view
    }

    func updateUIView(_ view: WorkbenchParityBoundsView, context: Context) {
        view.accessibilityIdentifier = identifier
        view.accessibilityLabel = identifier
        view.windowSafeArea = windowSafeArea
    }
}

private final class WorkbenchParityBoundsView: UIView {
    var windowSafeArea = false

    override var accessibilityFrame: CGRect {
        get {
            if windowSafeArea, let window {
                return UIAccessibility.convertToScreenCoordinates(window.safeAreaLayoutGuide.layoutFrame, in: window)
            }
            return UIAccessibility.convertToScreenCoordinates(bounds, in: self)
        }
        set { super.accessibilityFrame = newValue }
    }
}
#endif
