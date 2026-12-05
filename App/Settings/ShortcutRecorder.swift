import SwiftUI
import UIKit

struct ShortcutRecorder: UIViewControllerRepresentable {
    let isRecording: Bool
    let onCapture: (String) -> Void
    let onCancel: () -> Void
    let onUnsupported: () -> Void

    func makeUIViewController(context: Context) -> ShortcutRecorderController { ShortcutRecorderController() }

    func updateUIViewController(_ controller: ShortcutRecorderController, context: Context) {
        controller.onCapture = onCapture
        controller.onCancel = onCancel
        controller.onUnsupported = onUnsupported
        controller.isRecording = isRecording
    }
}

final class ShortcutRecorderController: UIViewController {
    var onCapture: ((String) -> Void)?
    var onCancel: (() -> Void)?
    var onUnsupported: (() -> Void)?
    var isRecording = false {
        didSet { if isRecording != oldValue { updateFocus() } }
    }
    private var appeared = false
    private var heldKeys: Set<UIKeyboardHIDUsage> = []
    override var canBecomeFirstResponder: Bool { true }

    override func viewDidAppear(_ animated: Bool) {
        super.viewDidAppear(animated)
        appeared = true
        updateFocus()
    }

    override func viewWillDisappear(_ animated: Bool) {
        super.viewWillDisappear(animated)
        appeared = false
        heldKeys.removeAll()
        updateFocus()
    }

    override func pressesBegan(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let keyboardPresses = presses.filter { $0.key != nil }
        guard isRecording || !heldKeys.isEmpty else {
            super.pressesBegan(presses, with: event)
            return
        }
        let keys = keyboardPresses.compactMap(\.key)
        let fresh = keys.filter { !heldKeys.contains($0.keyCode) }
        heldKeys.formUnion(keys.map(\.keyCode))
        if isRecording, let key = fresh.first(where: { !Self.isModifier($0.keyCode) }) {
            if key.keyCode == .keyboardEscape && key.modifierFlags.isDisjoint(with: [.command, .control, .alternate, .shift]) {
                onCancel?()
            } else if let binding = MobileShortcutGesture(characters: key.charactersIgnoringModifiers,
                                                          code: key.keyCode, flags: key.modifierFlags) {
                onCapture?(binding.serialized)
            } else {
                onUnsupported?()
            }
        }
        let other = presses.subtracting(keyboardPresses)
        if !other.isEmpty { super.pressesBegan(other, with: event) }
    }

    override func pressesEnded(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let other = release(presses)
        if !other.isEmpty { super.pressesEnded(other, with: event) }
    }

    override func pressesCancelled(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let other = release(presses)
        if !other.isEmpty { super.pressesCancelled(other, with: event) }
    }

    private func release(_ presses: Set<UIPress>) -> Set<UIPress> {
        let other = presses.filter { press in
            guard let code = press.key?.keyCode else { return true }
            return heldKeys.remove(code) == nil
        }
        updateFocus()
        return other
    }

    private func updateFocus() {
        if appeared && isRecording {
            if !isFirstResponder { becomeFirstResponder() }
        } else if heldKeys.isEmpty && isFirstResponder {
            resignFirstResponder()
        }
    }

    private static func isModifier(_ code: UIKeyboardHIDUsage) -> Bool {
        (UIKeyboardHIDUsage.keyboardLeftControl.rawValue...UIKeyboardHIDUsage.keyboardRightGUI.rawValue).contains(code.rawValue)
            || code == .keyboardCapsLock
    }
}
