import SwiftUI

struct TimelineViewport: UIViewRepresentable {
    let configure: (TimelineViewportView) -> Void

    struct ZoomRequest: Equatable {
        var id = UUID()
        var multiplier: CGFloat = 1
    }

    func makeUIView(context: Context) -> TimelineViewportView {
        TimelineViewportView()
    }

    func updateUIView(_ view: TimelineViewportView, context: Context) {
        configure(view)
    }
}
