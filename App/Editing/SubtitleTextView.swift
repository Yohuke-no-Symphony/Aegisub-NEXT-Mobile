import UIKit

final class SubtitleTextView: UITextView {
    var onAdvance: (() -> Void)?

    func configureEditingAccessory() {
        let toolbar = UIToolbar()
        toolbar.items = [
            UIBarButtonItem(title: "下一条", primaryAction: UIAction { [weak self] _ in self?.onAdvance?() }),
            .flexibleSpace(),
            UIBarButtonItem(systemItem: .done, primaryAction: UIAction { [weak self] _ in self?.resignFirstResponder() })
        ]
        toolbar.sizeToFit()
        inputAccessoryView = toolbar
    }

    override func pressesBegan(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        if let onAdvance, markedTextRange == nil,
           let key = presses.first?.key, key.keyCode == .keyboardReturnOrEnter,
           key.modifierFlags.isDisjoint(with: [.shift, .control, .alternate, .command]) {
            onAdvance()
            return
        }
        super.pressesBegan(presses, with: event)
    }
}
