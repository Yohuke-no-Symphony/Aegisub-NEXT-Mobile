import SwiftUI

struct WorkbenchFlowLayout: Layout {
    let horizontalSpacing: CGFloat
    let verticalSpacing: CGFloat

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        arrangement(width: proposal.width ?? .infinity, subviews: subviews).size
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let positions = arrangement(width: bounds.width, subviews: subviews).positions
        for (subview, point) in zip(subviews, positions) {
            subview.place(at: CGPoint(x: bounds.minX + point.x, y: bounds.minY + point.y), anchor: .topLeading, proposal: .unspecified)
        }
    }

    private func arrangement(width: CGFloat, subviews: Subviews) -> (size: CGSize, positions: [CGPoint]) {
        var size = CGSize.zero
        var positions: [CGPoint] = []
        var x: CGFloat = 0
        var y: CGFloat = 0
        for view in subviews {
            let item = view.sizeThatFits(.unspecified)
            if x > 0 && x + item.width > width { x = 0; y = size.height + verticalSpacing }
            positions.append(CGPoint(x: x, y: y))
            size.width = max(size.width, x + item.width)
            size.height = max(size.height, y + item.height)
            x += item.width + horizontalSpacing
        }
        return (size, positions)
    }
}
