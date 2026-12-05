import SwiftUI
import UIKit

struct KaraokeAxisInput: UIViewRepresentable {
    static let holdDuration: TimeInterval = 0.4
    let tap: (CGPoint) -> Void
    let canHold: (CGPoint) -> Bool
    let beginHold: (CGPoint) -> Void
    let move: (CGFloat) -> Void
    let end: (CGFloat) -> Void
    let beginPan: () -> Void
    let pan: (CGFloat) -> Void
    let cancel: () -> Void
    let zoom: (CGFloat, CGFloat) -> Void

    func makeCoordinator() -> Coordinator { Coordinator(parent: self) }

    func makeUIView(context: Context) -> UIView {
        let view = UIView()
        view.backgroundColor = .clear
        view.isMultipleTouchEnabled = true
        view.isAccessibilityElement = false
        let coordinator = context.coordinator
        let hold = UILongPressGestureRecognizer(target: coordinator, action: #selector(Coordinator.held))
        hold.minimumPressDuration = Self.holdDuration
        hold.allowableMovement = 7
        hold.delegate = coordinator
        let pan = UIPanGestureRecognizer(target: coordinator, action: #selector(Coordinator.panned))
        pan.maximumNumberOfTouches = 1
        pan.delegate = coordinator
        pan.require(toFail: hold)
        let pinch = UIPinchGestureRecognizer(target: coordinator, action: #selector(Coordinator.pinched))
        let tap = UITapGestureRecognizer(target: coordinator, action: #selector(Coordinator.tapped))
        tap.require(toFail: hold)
        tap.require(toFail: pan)
        for gesture in [hold, pan, pinch, tap] { view.addGestureRecognizer(gesture) }
        return view
    }

    func updateUIView(_ uiView: UIView, context: Context) { context.coordinator.parent = self }

    final class Coordinator: NSObject, UIGestureRecognizerDelegate {
        var parent: KaraokeAxisInput
        private var holdStart = CGPoint.zero
        private var panStart = CGPoint.zero
        private var holdAnchor = CGPoint.zero
        private var movedAfterHold = false

        init(parent: KaraokeAxisInput) { self.parent = parent }

        func gestureRecognizer(_ recognizer: UIGestureRecognizer, shouldReceive touch: UITouch) -> Bool {
            let point = touch.location(in: recognizer.view)
            if recognizer is UILongPressGestureRecognizer {
                holdStart = point
                return parent.canHold(point)
            }
            if recognizer is UIPanGestureRecognizer { panStart = point }
            return true
        }

        func gestureRecognizerShouldBegin(_ recognizer: UIGestureRecognizer) -> Bool {
            guard recognizer is UIPanGestureRecognizer else { return true }
            let here = recognizer.location(in: recognizer.view)
            return abs(here.x - panStart.x) > abs(here.y - panStart.y)
        }

        func gestureRecognizer(_ recognizer: UIGestureRecognizer,
                               shouldBeRequiredToFailBy other: UIGestureRecognizer) -> Bool {
            guard let scroll = other.view as? UIScrollView, other === scroll.panGestureRecognizer else { return false }
            return recognizer is UIPanGestureRecognizer || recognizer is UILongPressGestureRecognizer
        }

        @objc func tapped(_ recognizer: UITapGestureRecognizer) {
            parent.tap(recognizer.location(in: recognizer.view))
        }

        @objc func held(_ recognizer: UILongPressGestureRecognizer) {
            let here = recognizer.location(in: recognizer.view)
            switch recognizer.state {
            case .began:
                holdAnchor = here
                movedAfterHold = false
                parent.beginHold(holdStart)
                UISelectionFeedbackGenerator().selectionChanged()
            case .changed, .ended:
                let delta = here.x - holdAnchor.x
                movedAfterHold = movedAfterHold || abs(delta) >= 2
                if recognizer.state == .ended { parent.end(movedAfterHold ? delta : 0) }
                else if movedAfterHold { parent.move(delta) }
            case .cancelled: parent.cancel()
            default: break
            }
        }

        @objc func panned(_ recognizer: UIPanGestureRecognizer) {
            let delta = recognizer.location(in: recognizer.view).x - panStart.x
            switch recognizer.state {
            case .began:
                parent.beginPan()
                parent.pan(delta)
            case .changed: parent.pan(delta)
            case .ended:
                parent.pan(delta)
                parent.cancel()
            case .cancelled: parent.cancel()
            default: break
            }
        }

        @objc func pinched(_ recognizer: UIPinchGestureRecognizer) {
            if recognizer.state == .began { parent.cancel() }
            if recognizer.state == .changed {
                parent.zoom(recognizer.scale, recognizer.location(in: recognizer.view).x)
                recognizer.scale = 1
            }
        }
    }
}
