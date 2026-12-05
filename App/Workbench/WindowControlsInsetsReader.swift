import SwiftUI
import UIKit

struct WindowControlsInsetsReader: UIViewRepresentable {
    @Binding var insets: EdgeInsets

    func makeUIView(context: Context) -> WindowControlsInsetsView {
        WindowControlsInsetsView()
    }

    func updateUIView(_ view: WindowControlsInsetsView, context: Context) {
        let binding = $insets
        view.onChange = { binding.wrappedValue = $0 }
    }
}

final class WindowControlsInsetsView: UIView {
    var onChange: ((EdgeInsets) -> Void)?
    private var measuredInsets = EdgeInsets()

    init() {
        super.init(frame: .zero)
        isUserInteractionEnabled = false
        let guide = layoutGuide(for: .safeArea(cornerAdaptation: .horizontal))
        let region = UIView()
        region.translatesAutoresizingMaskIntoConstraints = false
        addSubview(region)
        NSLayoutConstraint.activate([
            region.leadingAnchor.constraint(equalTo: guide.leadingAnchor),
            region.trailingAnchor.constraint(equalTo: guide.trailingAnchor),
            region.topAnchor.constraint(equalTo: guide.topAnchor),
            region.bottomAnchor.constraint(equalTo: guide.bottomAnchor)
        ])
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is unavailable") }

    override func layoutSubviews() {
        super.layoutSubviews()
        guard window != nil else { return }
        let regular = directionalEdgeInsets(for: .safeArea())
        let adapted = directionalEdgeInsets(for: .safeArea(cornerAdaptation: .horizontal))
        let insets = EdgeInsets(top: 0, leading: max(0, adapted.leading - regular.leading),
                               bottom: 0, trailing: max(0, adapted.trailing - regular.trailing))
        guard measuredInsets != insets else { return }
        measuredInsets = insets
        Task { @MainActor [weak self] in
            guard let self, measuredInsets == insets else { return }
            onChange?(insets)
        }
    }
}
