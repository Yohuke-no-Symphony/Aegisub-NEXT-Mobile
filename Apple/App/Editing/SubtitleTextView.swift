import UIKit

final class SubtitleTextView: UITextView {
    var onAdvance: (() -> Void)?
    var requestsEditingFocus = false {
        didSet { if requestsEditingFocus && !oldValue { scheduleEditingFocus() } }
    }
    private var focusScheduled = false

    override func setMarkedText(_ markedText: String?, selectedRange: NSRange) {
        if markedTextRange == nil {
            (delegate as? TextKitSelectionCoordinator)?.beginComposition(self.selectedRange)
        }
        super.setMarkedText(markedText, selectedRange: selectedRange)
    }

    override func unmarkText() {
        super.unmarkText()
        (delegate as? TextKitSelectionCoordinator)?.textViewDidChange(self)
    }

    override func didMoveToWindow() {
        super.didMoveToWindow()
        scheduleEditingFocus()
    }

    private func scheduleEditingFocus() {
        guard requestsEditingFocus, window != nil, !isFirstResponder, !focusScheduled else { return }
        focusScheduled = true
        Task { @MainActor [weak self] in
            guard let self else { return }
            focusScheduled = false
            if requestsEditingFocus, window != nil, !isFirstResponder { _ = becomeFirstResponder() }
        }
    }

    override func pressesBegan(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        if presses.count == 1, let press = presses.first, let key = MobileShortcutKey(press: press),
           window?.handleWorkbenchShortcut(key) == true { return }
        if let onAdvance, markedTextRange == nil,
           let key = presses.first?.key, key.keyCode == .keyboardReturnOrEnter || key.keyCode == .keypadEnter,
           key.modifierFlags.isDisjoint(with: [.shift, .control, .alternate, .command]) {
            onAdvance()
            return
        }
        super.pressesBegan(presses, with: event)
    }
}
