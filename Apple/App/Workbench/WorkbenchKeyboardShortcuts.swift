import SwiftUI
import UIKit

struct WorkbenchKeyboardShortcuts: UIViewRepresentable {
    let presentation: WorkbenchKeyboardPresentation
    let bindings: [MobileShortcut: MobileShortcutKey]
    let perform: (MobileShortcut) -> Void

    func makeUIView(context: Context) -> WorkbenchKeyboardAnchor {
        let anchor = WorkbenchKeyboardAnchor()
        anchor.keyboard.presentation = presentation
        return anchor
    }

    func updateUIView(_ anchor: WorkbenchKeyboardAnchor, context: Context) {
        anchor.keyboard.perform = perform
        anchor.keyboard.update(bindings, locale: context.environment.locale)
    }
}

final class WorkbenchKeyboardAnchor: UIView {
    let keyboard = WorkbenchKeyboardInteraction()
    override var canBecomeFirstResponder: Bool { true }

    override func willMove(toWindow newWindow: UIWindow?) {
        if newWindow !== window { window?.removeInteraction(keyboard) }
        super.willMove(toWindow: newWindow)
    }

    override func didMoveToWindow() {
        super.didMoveToWindow()
        if let window, keyboard.view !== window {
            keyboard.anchor = self
            window.addInteraction(keyboard)
        }
    }
}

@MainActor
final class WorkbenchKeyboardInteraction: NSObject, UIInteraction {
    private(set) weak var view: UIView?
    weak var anchor: WorkbenchKeyboardAnchor?
    var perform: ((MobileShortcut) -> Void)?
    private var bindings: [MobileShortcut: MobileShortcutKey] = [:]
    private var locale = Locale.autoupdatingCurrent
    private weak var controller: UIViewController?
    private var registered: [UIKeyCommand] = []
    var presentation: WorkbenchKeyboardPresentation?
    private weak var editingField: UIView?

    func update(_ next: [MobileShortcut: MobileShortcutKey], locale: Locale) {
        guard bindings != next || self.locale != locale || controller !== (view as? UIWindow)?.rootViewController else { return }
        bindings = next
        self.locale = locale
        rebuild()
    }

    func willMove(to view: UIView?) {
        NotificationCenter.default.removeObserver(self)
        presentation?.attach(to: nil)
        editingField = nil
        unregister()
    }

    func didMove(to view: UIView?) {
        self.view = view
        guard let window = view as? UIWindow else { return }
        NotificationCenter.default.addObserver(self, selector: #selector(activateWindow),
                                               name: UIWindow.didBecomeKeyNotification, object: window)
        NotificationCenter.default.addObserver(self, selector: #selector(activateWindow),
                                               name: UIScene.didActivateNotification, object: window.windowScene)
        editingField = window.workbenchFirstResponder.flatMap { $0 is UITextInput ? $0 : nil }
        for name in [UITextField.textDidBeginEditingNotification, UITextView.textDidBeginEditingNotification,
                     UITextField.textDidEndEditingNotification, UITextView.textDidEndEditingNotification] {
            NotificationCenter.default.addObserver(self, selector: #selector(editingChanged(_:)), name: name, object: nil)
        }
        presentation?.attach(to: window)
        activateWindow()
    }

    @objc private func activateWindow() {
        rebuild()
        guard let window = view as? UIWindow, window.isKeyWindow,
              window.rootViewController?.presentedViewController == nil,
              !bindings.isEmpty, window.workbenchFirstResponder == nil else { return }
        anchor?.becomeFirstResponder()
    }

    @objc private func editingChanged(_ notification: Notification) {
        guard let field = notification.object as? UIView else { return }
        switch notification.name {
        case UITextField.textDidBeginEditingNotification, UITextView.textDidBeginEditingNotification:
            guard field.window === view, field !== editingField else { return }
            editingField = field
        default:
            guard field === editingField else { return }
            editingField = nil
        }
        rebuild()
    }

    private func unregister() {
        for command in registered { controller?.removeKeyCommand(command) }
        registered.removeAll()
        controller = nil
    }

    private func rebuild() {
        unregister()
        guard let root = (view as? UIWindow)?.rootViewController else { return }
        controller = root
        for (action, key) in bindings where editingField == nil || !key.reservedForTextInput {
            var title = action.title
            title.locale = locale
            let command = key.command(title: String(localized: title), action: #selector(UIWindow.runWorkbenchShortcut(_:)))
            root.addKeyCommand(command)
            registered.append(command)
        }
        UIMenuSystem.main.setNeedsRebuild()
    }

    func dispatch(input: String, modifiers: UIKeyModifierFlags) {
        guard let window = view as? UIWindow, window.isKeyWindow,
              window.rootViewController?.presentedViewController == nil,
              let (command, key) = bindings.first(where: { $0.value.input == input && $0.value.modifiers == modifiers }) else { return }
        let focus = window.workbenchFirstResponder
        if (editingField != nil || focus is UITextInput) && key.reservedForTextInput { return }
        if let timeline = focus as? TimelineViewportView, timeline.hasActiveEditGesture { return }
        perform?(command)
    }
}

private extension UIView {
    var workbenchFirstResponder: UIView? {
        if isFirstResponder { return self }
        for child in subviews {
            if let responder = child.workbenchFirstResponder { return responder }
        }
        return nil
    }
}

extension UIWindow {
    private var workbenchKeyboard: WorkbenchKeyboardInteraction? {
        interactions.compactMap { $0 as? WorkbenchKeyboardInteraction }.first
    }

    @objc fileprivate func runWorkbenchShortcut(_ sender: UIKeyCommand) {
        guard let input = sender.input else { return }
        workbenchKeyboard?.dispatch(input: input, modifiers: sender.modifierFlags)
    }

    func handleTimelineShortcut(_ key: MobileShortcutKey) {
        workbenchKeyboard?.dispatch(input: key.input, modifiers: key.modifiers)
    }
}
