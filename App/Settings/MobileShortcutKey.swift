import SwiftUI
import UIKit

struct MobileShortcutKey: Equatable {
    let input: String
    let modifiers: UIKeyModifierFlags

    var reservedForTextInput: Bool {
        if let scalar = input.unicodeScalars.first, (0xF704...0xF70F).contains(scalar.value) { return false }
        if modifiers.isDisjoint(with: [.command, .control]) { return true }
        if modifiers.contains(.alternate) && !modifiers.contains(.command) { return true }
        return ["a", "c", "v", "x", "z", "y", " ", "\r", "\t", UIKeyCommand.inputDelete,
                String(KeyEquivalent.deleteForward.character), UIKeyCommand.inputLeftArrow, UIKeyCommand.inputRightArrow,
                UIKeyCommand.inputUpArrow, UIKeyCommand.inputDownArrow, UIKeyCommand.inputEscape,
                String(KeyEquivalent.home.character), String(KeyEquivalent.end.character),
                String(KeyEquivalent.pageUp.character), String(KeyEquivalent.pageDown.character)].contains(input)
    }

    init?(_ shortcut: String) {
        guard let binding = MobileShortcut.parse(shortcut) else { return nil }
        let mappedKeys: [Character: String] = [
            KeyEquivalent.delete.character: UIKeyCommand.inputDelete,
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
