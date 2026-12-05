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
    var deleteClips: (() -> Void)? {
        didSet {
            if (oldValue == nil) != (deleteClips == nil) && isFirstResponder { UIMenuSystem.main.setNeedsRebuild() }
        }
    }

    var hasClipActions: Bool { copyClips != nil || pasteClips != nil || deleteClips != nil }
    override var canBecomeFirstResponder: Bool { true }

    override var keyCommands: [UIKeyCommand]? {
        var commands: [UIKeyCommand] = []
        if copyClips != nil, let copy = shortcuts.copy {
            commands.append(copy.command(title: String(localized: "复制片段"), action: #selector(copySelection(_:))))
        }
        if pasteClips != nil, let paste = shortcuts.paste {
            commands.append(paste.command(title: String(localized: "粘贴片段"), action: #selector(pasteSelection(_:))))
        }
        if deleteClips != nil, let delete = shortcuts.delete {
            let title = String(localized: "删除片段", locale: MobileSettings.shared.locale)
            commands.append(delete.command(title: title, action: #selector(deleteSelection(_:))))
            if let backspace = shortcuts.alternateBackspace {
                commands.append(backspace.command(title: title, action: #selector(deleteSelection(_:))))
            }
        }
        return commands
    }

    @objc private func copySelection(_ sender: UIKeyCommand) { copyClips?() }
    @objc private func pasteSelection(_ sender: UIKeyCommand) { pasteClips?() }
    @objc private func deleteSelection(_ sender: UIKeyCommand) { deleteClips?() }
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
        alternateBackspace = delete == MobileShortcutKey("Delete") && !settings.hasBackspaceShortcut
            ? MobileShortcutKey("Back") : nil
    }
}
