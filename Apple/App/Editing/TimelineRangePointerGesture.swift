import UIKit
import UIKit.UIGestureRecognizerSubclass

final class TimelineRangePointerGesture: UIGestureRecognizer {
    private(set) var initialLocation: CGPoint = .zero
    private(set) var pointerLocation: CGPoint = .zero
    private(set) var crossedDragThreshold = false
    var acceptsLocation: ((CGPoint) -> Bool)?

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent) {
        guard state == .possible, touches.count == 1, let touch = touches.first, let view,
              touch.type == .indirectPointer, event.modifierFlags.contains(.shift),
              event.buttonMask.contains(.primary), acceptsLocation?(touch.location(in: view)) == true else {
            state = state == .possible ? .failed : .cancelled
            return
        }
        initialLocation = touch.location(in: view)
        pointerLocation = initialLocation
        state = .began
    }

    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent) {
        guard let touch = touches.first, let view else { return }
        updateLocation(touch.location(in: view))
        state = .changed
    }

    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent) {
        guard let touch = touches.first, let view else { state = .cancelled; return }
        updateLocation(touch.location(in: view))
        state = .ended
    }

    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent) {
        state = .cancelled
    }

    override func reset() {
        super.reset()
        crossedDragThreshold = false
    }

    private func updateLocation(_ next: CGPoint) {
        pointerLocation = next
        if hypot(next.x - initialLocation.x, next.y - initialLocation.y) >= 3 {
            crossedDragThreshold = true
        }
    }
}
