import SwiftUI
import UIKit

struct ClipShortcutResponder: UIViewRepresentable {
    let focusRequest: Int
    let enabled: Bool
    let shortcuts: ClipHardwareShortcuts
    let copy: (() -> Void)?
    let paste: (() -> Void)?

    func makeUIView(context: Context) -> ClipShortcutResponderView {
        let view = ClipShortcutResponderView()
        view.isAccessibilityElement = false
        return view
    }

    func updateUIView(_ view: ClipShortcutResponderView, context: Context) {
        view.shortcuts = shortcuts
        view.copyClips = enabled ? copy : nil
        view.pasteClips = enabled ? paste : nil
        if view.focusRequest != focusRequest {
            view.focusRequest = focusRequest
            let request = focusRequest
            if enabled {
                DispatchQueue.main.async { [weak view] in
                    guard let view, view.focusRequest == request, view.hasClipActions else { return }
                    view.becomeFirstResponder()
                }
            }
        }
        if !enabled && view.isFirstResponder { view.resignFirstResponder() }
    }
}

@MainActor
class ClipShortcutResponderView: UIView {
    var focusRequest = 0
    var shortcuts = ClipHardwareShortcuts() {
        didSet {
            if oldValue != shortcuts && isFirstResponder { UIMenuSystem.main.setNeedsRebuild() }
        }
    }
    var copyClips: (() -> Void)? {
        didSet {
            if (oldValue == nil) != (copyClips == nil) && isFirstResponder { UIMenuSystem.main.setNeedsRebuild() }
        }
    }
    var pasteClips: (() -> Void)? {
        didSet {
            if (oldValue == nil) != (pasteClips == nil) && isFirstResponder { UIMenuSystem.main.setNeedsRebuild() }
        }
    }

    var hasClipActions: Bool { copyClips != nil || pasteClips != nil }
    override var canBecomeFirstResponder: Bool { true }

    override var keyCommands: [UIKeyCommand]? {
        var commands: [UIKeyCommand] = []
        if copyClips != nil, let copy = shortcuts.copy {
            commands.append(copy.command(title: String(localized: "复制片段"), action: #selector(copySelection)))
        }
        if pasteClips != nil, let paste = shortcuts.paste {
            commands.append(paste.command(title: String(localized: "粘贴片段"), action: #selector(pasteSelection)))
        }
        return commands
    }

    @objc private func copySelection() { copyClips?() }
    @objc private func pasteSelection() { pasteClips?() }
}

struct ClipHardwareShortcuts: Equatable {
    let copy: ClipShortcutKey?
    let paste: ClipShortcutKey?

    @MainActor init(settings: MobileSettings = .shared) {
        copy = ClipShortcutKey(settings.shortcut(.copyClips))
        paste = ClipShortcutKey(settings.shortcut(.pasteClips))
    }
}

struct ClipShortcutKey: Equatable {
    let input: String
    let modifiers: UIKeyModifierFlags

    init?(_ shortcut: String) {
        guard let binding = MobileShortcut.parse(shortcut) else { return nil }
        let mappedKeys: [Character: String] = [
            KeyEquivalent.escape.character: UIKeyCommand.inputEscape,
            KeyEquivalent.leftArrow.character: UIKeyCommand.inputLeftArrow,
            KeyEquivalent.rightArrow.character: UIKeyCommand.inputRightArrow,
            KeyEquivalent.upArrow.character: UIKeyCommand.inputUpArrow,
            KeyEquivalent.downArrow.character: UIKeyCommand.inputDownArrow
        ]
        input = mappedKeys[binding.key.character] ?? String(binding.key.character)
        var flags: UIKeyModifierFlags = []
        if binding.modifiers.contains(.command) { flags.insert(.command) }
        if binding.modifiers.contains(.control) { flags.insert(.control) }
        if binding.modifiers.contains(.option) { flags.insert(.alternate) }
        if binding.modifiers.contains(.shift) { flags.insert(.shift) }
        modifiers = flags
    }

    @MainActor func command(title: String, action: Selector) -> UIKeyCommand {
        let command = UIKeyCommand(title: title, action: action, input: input, modifierFlags: modifiers)
        command.wantsPriorityOverSystemBehavior = true
        return command
    }
}
