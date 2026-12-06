import SwiftUI
import UIKit

struct MobileShortcutKey: Equatable {
    let input: String
    let modifiers: UIKeyModifierFlags

    private static let specialInputs = [
        "Back": UIKeyCommand.inputDelete, "Escape": UIKeyCommand.inputEscape,
        "Left": UIKeyCommand.inputLeftArrow, "Right": UIKeyCommand.inputRightArrow,
        "Up": UIKeyCommand.inputUpArrow, "Down": UIKeyCommand.inputDownArrow,
        "Home": UIKeyCommand.inputHome, "End": UIKeyCommand.inputEnd,
        "PageUp": UIKeyCommand.inputPageUp, "PageDown": UIKeyCommand.inputPageDown
    ]
    private static let functionKeys = [UIKeyCommand.f1, UIKeyCommand.f2, UIKeyCommand.f3, UIKeyCommand.f4,
                                       UIKeyCommand.f5, UIKeyCommand.f6, UIKeyCommand.f7, UIKeyCommand.f8,
                                       UIKeyCommand.f9, UIKeyCommand.f10, UIKeyCommand.f11, UIKeyCommand.f12]

    var reservedForTextInput: Bool {
        if Self.functionKeys.contains(input) { return false }
        if modifiers.isDisjoint(with: [.command, .control]) { return true }
        if modifiers.contains(.alternate) && !modifiers.contains(.command) { return true }
        return ["a", "c", "v", "x", "z", "y", " ", "\r", "\t", String(KeyEquivalent.deleteForward.character)].contains(input)
            || Self.specialInputs.values.contains(input)
    }

    init(input: String, modifiers: UIKeyModifierFlags) {
        self.input = input
        self.modifiers = modifiers
    }

    init?(_ shortcut: String) {
        guard let binding = MobileShortcutGesture(shortcut) else { return nil }
        if binding.name.first == "F", let number = Int(binding.name.dropFirst()), (1...12).contains(number) {
            input = Self.functionKeys[number - 1]
        } else {
            input = Self.specialInputs[binding.name] ?? String(binding.key.character)
        }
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
