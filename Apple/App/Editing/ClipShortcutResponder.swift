import SwiftUI
import UIKit

struct ClipShortcutResponder: UIViewRepresentable {
    let keyboard: WorkbenchKeyboardInteraction
    let focusRequest: Int
    let enabled: Bool
    let shortcuts: ClipHardwareShortcuts
    let copy: (() -> Void)?
    let paste: (() -> Void)?
    let subtitleActions: [MobileShortcut: () -> Void]

    func makeUIView(context: Context) -> SubtitleShortcutResponderView {
        let view = SubtitleShortcutResponderView()
        view.keyboard = keyboard
        view.isAccessibilityElement = false
        return view
    }

    func updateUIView(_ view: SubtitleShortcutResponderView, context: Context) {
        view.shortcuts = shortcuts
        view.copyClips = enabled ? copy : nil
        view.pasteClips = enabled ? paste : nil
        view.actions = subtitleActions
        keyboard.updateSubtitleSource(view)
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

    static func dismantleUIView(_ view: SubtitleShortcutResponderView, coordinator: Void) {
        view.actions = [:]
        view.keyboard?.updateSubtitleSource(view)
    }
}

final class SubtitleShortcutResponderView: ClipShortcutResponderView {
    weak var keyboard: WorkbenchKeyboardInteraction?
    var actions: [MobileShortcut: () -> Void] = [:]

    override func didMoveToWindow() {
        super.didMoveToWindow()
        keyboard?.updateSubtitleSource(self)
    }
}

@MainActor
class ClipShortcutResponderView: WorkbenchShortcutResponderView {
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
    var deleteClips: (() -> Void)? {
        didSet {
            if (oldValue == nil) != (deleteClips == nil) && isFirstResponder { UIMenuSystem.main.setNeedsRebuild() }
        }
    }

    var hasClipActions: Bool { copyClips != nil || pasteClips != nil || deleteClips != nil }
    var acceptsClipShortcuts: Bool { window?.acceptsWorkbenchShortcuts == true }
    override var canBecomeFirstResponder: Bool { true }

    override var keyCommands: [UIKeyCommand]? {
        var commands: [UIKeyCommand] = []
        if copyClips != nil, let copy = shortcuts.copy {
            commands += copy.commands(title: String(localized: "复制片段"), action: #selector(copySelection(_:)))
        }
        if pasteClips != nil, let paste = shortcuts.paste {
            commands += paste.commands(title: String(localized: "粘贴片段"), action: #selector(pasteSelection(_:)))
        }
        if deleteClips != nil, let delete = shortcuts.delete {
            let title = String(localized: "删除片段", locale: MobileSettings.shared.locale)
            commands += delete.commands(title: title, action: #selector(deleteSelection(_:)))
            if let backspace = shortcuts.alternateBackspace {
                commands += backspace.commands(title: title, action: #selector(deleteSelection(_:)))
            }
        }
        return commands + (super.keyCommands ?? [])
    }

    override func canPerformAction(_ action: Selector, withSender sender: Any?) -> Bool {
        if action == #selector(copy(_:)) {
            return acceptsClipShortcuts && copyClips != nil && shortcuts.copy == MobileShortcutKey("CmdOrCtrl+C")
        }
        if action == #selector(paste(_:)) {
            return acceptsClipShortcuts && pasteClips != nil && shortcuts.paste == MobileShortcutKey("CmdOrCtrl+V")
        }
        if action == #selector(delete(_:)) {
            return acceptsClipShortcuts && deleteClips != nil
                && (shortcuts.alternateBackspace != nil || shortcuts.delete == MobileShortcutKey("Back"))
        }
        return super.canPerformAction(action, withSender: sender)
    }

    override func copy(_ sender: Any?) {
        if canPerformAction(#selector(copy(_:)), withSender: sender) { copyClips?() }
    }

    override func paste(_ sender: Any?) {
        if canPerformAction(#selector(paste(_:)), withSender: sender) { pasteClips?() }
    }

    override func delete(_ sender: Any?) {
        if canPerformAction(#selector(delete(_:)), withSender: sender) { deleteClips?() }
    }

    @discardableResult
    override func handleShortcut(_ key: MobileShortcutKey) -> Bool {
        guard acceptsClipShortcuts else { return false }
        let operation: (() -> Void)?
        if key == shortcuts.copy { operation = copyClips }
        else if key == shortcuts.paste { operation = pasteClips }
        else if key == shortcuts.delete || key == shortcuts.alternateBackspace { operation = deleteClips }
        else { operation = nil }
        guard let operation else { return super.handleShortcut(key) }
        operation()
        return true
    }

    @objc private func copySelection(_ sender: UIKeyCommand) {
        if acceptsClipShortcuts { copyClips?() }
    }

    @objc private func pasteSelection(_ sender: UIKeyCommand) {
        if acceptsClipShortcuts { pasteClips?() }
    }

    @objc private func deleteSelection(_ sender: UIKeyCommand) {
        if acceptsClipShortcuts { deleteClips?() }
    }
}

struct ClipHardwareShortcuts: Equatable {
    let copy: MobileShortcutKey?
    let paste: MobileShortcutKey?
    let delete: MobileShortcutKey?

    let alternateBackspace: MobileShortcutKey?

    @MainActor init(settings: MobileSettings = .shared) {
        copy = MobileShortcutKey(settings.shortcut(.copyClips))
        paste = MobileShortcutKey(settings.shortcut(.pasteClips))
        delete = MobileShortcutKey(settings.shortcut(.deleteSubtitle))
        alternateBackspace = settings.alternateClipBackspace
    }
}
