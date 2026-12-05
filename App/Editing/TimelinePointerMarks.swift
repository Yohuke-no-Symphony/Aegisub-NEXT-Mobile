import UIKit

final class TimelinePointerMarks: UIView {
    private var showsVerticalArrows = false

    init() {
        super.init(frame: CGRect(x: 0, y: 0, width: 40, height: 40))
        isHidden = true
        isOpaque = false
        isUserInteractionEnabled = false
        backgroundColor = .clear
        registerForTraitChanges([UITraitUserInterfaceStyle.self]) { (view: Self, _) in
            view.setNeedsDisplay()
        }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is unavailable") }

    func show(at point: CGPoint, edge: TimelineViewportContent.Drag.Edge) {
        if showsVerticalArrows != (edge == .move) {
            showsVerticalArrows = edge == .move
            setNeedsDisplay()
        }
        center = point
        isHidden = false
    }

    override func draw(_ rect: CGRect) {
        guard let context = UIGraphicsGetCurrentContext() else { return }
        let dark = traitCollection.userInterfaceStyle == .dark
        context.setFillColor((dark ? UIColor.white : UIColor.black).cgColor)
        context.setStrokeColor((dark ? UIColor.black : UIColor.white).cgColor)
        context.setLineWidth(1.5)
        context.setLineJoin(.round)
        context.translateBy(x: bounds.midX, y: bounds.midY)
        for direction in 0..<4 {
            if showsVerticalArrows || direction.isMultiple(of: 2) {
                context.move(to: CGPoint(x: 18, y: 0))
                context.addLine(to: CGPoint(x: 12, y: -4))
                context.addLine(to: CGPoint(x: 12, y: 4))
                context.closePath()
            }
            context.rotate(by: .pi / 2)
        }
        context.drawPath(using: .fillStroke)
    }
}
