import UIKit

final class SubtitleTextView: UITextView {
    var onAdvance: (() -> Void)?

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
