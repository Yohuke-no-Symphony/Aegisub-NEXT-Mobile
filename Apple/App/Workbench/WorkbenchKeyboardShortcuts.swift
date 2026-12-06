import SwiftUI
import UIKit

struct WorkbenchKeyboardShortcuts: UIViewRepresentable {
    let keyboard: WorkbenchKeyboardInteraction
    let presentation: WorkbenchKeyboardPresentation
    let enabled: Bool
    let bindings: [MobileShortcut: [MobileShortcutKey]]
    let perform: (MobileShortcut) -> Void

    func makeUIView(context: Context) -> WorkbenchKeyboardAnchor {
        let anchor = WorkbenchKeyboardAnchor(keyboard: keyboard)
        keyboard.presentation = presentation
        return anchor
    }

    func updateUIView(_ anchor: WorkbenchKeyboardAnchor, context: Context) {
        anchor.keyboard.perform = perform
        anchor.keyboard.update(bindings, enabled: enabled, locale: context.environment.locale)
    }
}

final class WorkbenchKeyboardAnchor: WorkbenchShortcutResponderView {
    let keyboard: WorkbenchKeyboardInteraction
    override var canBecomeFirstResponder: Bool { true }

    init(keyboard: WorkbenchKeyboardInteraction) {
        self.keyboard = keyboard
        super.init(frame: .zero)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError() }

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
    private var bindings: [MobileShortcut: [MobileShortcutKey]] = [:]
    private var enabled = false
    private var locale = Locale.autoupdatingCurrent
    private weak var controller: UIViewController?
    private var registered: [UIKeyCommand] = []
    var presentation: WorkbenchKeyboardPresentation?
    private weak var editingField: UIView?
    private weak var subtitleSource: SubtitleShortcutResponderView?
    private var subtitleCommands = Set<MobileShortcut>()

    func update(_ next: [MobileShortcut: [MobileShortcutKey]], enabled: Bool, locale: Locale) {
        guard bindings != next || self.enabled != enabled || self.locale != locale ||
              controller !== (view as? UIWindow)?.rootViewController else { return }
        bindings = next
        self.enabled = enabled
        self.locale = locale
        activateWindow()
    }

    func updateSubtitleSource(_ source: SubtitleShortcutResponderView) {
        if !source.actions.isEmpty, let window = source.window, view == nil || window === view {
            subtitleSource = source
        } else if subtitleSource === source {
            subtitleSource = nil
        }
        let commands = subtitleSource.map { Set($0.actions.keys) } ?? []
        guard commands != subtitleCommands else { return }
        subtitleCommands = commands
        rebuild()
        Task { @MainActor [weak self] in self?.restoreFocus() }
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
        restoreFocus()
    }

    private func restoreFocus() {
        guard let window = view as? UIWindow, window.isKeyWindow,
              acceptsShortcuts, !registered.isEmpty, window.workbenchFirstResponder == nil else { return }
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
            Task { @MainActor [weak self] in self?.activateWindow() }
            return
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
        if enabled {
            let focus = (view as? UIWindow)?.workbenchFirstResponder
            registered = availableBindings(focus: focus).flatMap(makeCommands)
            for command in registered { root.addKeyCommand(command) }
        }
        UIMenuSystem.main.setNeedsRebuild()
    }

    var acceptsShortcuts: Bool {
        guard enabled, let window = view as? UIWindow else { return false }
        return window.isKeyWindow && window.rootViewController?.presentedViewController == nil
    }

    private func availableBindings(focus: UIView?) -> [(MobileShortcut, MobileShortcutKey)] {
        let textInput = editingField ?? (focus is UITextInput ? focus : nil)
        return MobileShortcut.allCases.flatMap { command -> [(MobileShortcut, MobileShortcutKey)] in
            if command.isSubtitlePanelAction {
                guard subtitleSource?.window === view, subtitleCommands.contains(command),
                      command != .deleteSubtitle || !(focus is TimelineViewportView) else { return [] }
            }
            return (bindings[command] ?? []).compactMap { key in
                let addsSubtitleFromEditor = command == .addSubtitle && textInput is SubtitleTextView
                    && (textInput as? SubtitleTextView)?.markedTextRange == nil && key.input == "\r" && key.modifiers == .command
                guard textInput == nil || !key.reservedForTextInput || addsSubtitleFromEditor else { return nil }
                return (command, key)
            }
        }
    }

    func commandsForFocusedResponder(_ responder: UIView) -> [UIKeyCommand] {
        guard acceptsShortcuts else { return [] }
        return availableBindings(focus: responder).flatMap(makeCommands)
    }

    private func makeCommands(_ binding: (MobileShortcut, MobileShortcutKey)) -> [UIKeyCommand] {
        let (action, key) = binding
        var title = action.title
        title.locale = locale
        return key.commands(title: String(localized: title), action: #selector(UIWindow.runWorkbenchShortcut(_:)))
    }

    @discardableResult
    func dispatch(input: String, modifiers: UIKeyModifierFlags) -> Bool {
        guard acceptsShortcuts, let window = view as? UIWindow else { return false }
        let focus = window.workbenchFirstResponder
        if let timeline = focus as? TimelineViewportView, timeline.hasActiveEditGesture { return false }
        let key = MobileShortcutKey(input: input, modifiers: modifiers)
        guard let (command, _) = availableBindings(focus: focus).first(where: { $0.1 == key }) else { return false }
        if command.isSubtitlePanelAction {
            subtitleSource?.actions[command]?()
        } else {
            perform?(command)
        }
        return true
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

    var acceptsWorkbenchShortcuts: Bool { workbenchKeyboard?.acceptsShortcuts == true }

    func workbenchCommands(for responder: UIView) -> [UIKeyCommand] {
        workbenchKeyboard?.commandsForFocusedResponder(responder) ?? []
    }

    @discardableResult
    func handleWorkbenchShortcut(_ key: MobileShortcutKey) -> Bool {
        workbenchKeyboard?.dispatch(input: key.input, modifiers: key.modifiers) == true
    }
}
