import UIKit

class WorkbenchShortcutResponderView: UIView {
    override var keyCommands: [UIKeyCommand]? {
        (super.keyCommands ?? []) + (window?.workbenchCommands(for: self) ?? [])
    }

    override func pressesBegan(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let unhandled = presses.filter { press in
            guard let key = MobileShortcutKey(press: press) else { return true }
            return !handleShortcut(key)
        }
        if !unhandled.isEmpty { super.pressesBegan(unhandled, with: event) }
    }

    @objc func runWorkbenchShortcut(_ sender: UIKeyCommand) {
        guard let input = sender.input else { return }
        handleShortcut(MobileShortcutKey(input: input, modifiers: sender.modifierFlags))
    }

    @discardableResult
    func handleShortcut(_ key: MobileShortcutKey) -> Bool {
        window?.handleWorkbenchShortcut(key) == true
    }
}
