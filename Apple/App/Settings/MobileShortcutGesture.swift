import SwiftUI
import UIKit

struct MobileShortcutGesture {
    static let enterInputs = ["\r", "\n", "\u{03}"]

    let name: String
    let key: KeyEquivalent
    let modifiers: EventModifiers

    private static let symbols: [String: Character] = [
        "OemComma": ",", "OemPeriod": ".", "OemPlus": "=", "OemMinus": "-", "OemQuestion": "/",
        "OemSemicolon": ";", "OemOpenBrackets": "[", "OemCloseBrackets": "]", "OemQuotes": "'",
        "OemPipe": "\\", "OemTilde": "`"
    ]
    private static let special: [(name: String, key: KeyEquivalent, code: UIKeyboardHIDUsage)] = [
        ("Enter", .return, .keyboardReturnOrEnter), ("Space", .space, .keyboardSpacebar),
        ("Tab", .tab, .keyboardTab), ("Delete", .deleteForward, .keyboardDeleteForward),
        ("Back", .delete, .keyboardDeleteOrBackspace), ("Escape", .escape, .keyboardEscape),
        ("Left", .leftArrow, .keyboardLeftArrow), ("Right", .rightArrow, .keyboardRightArrow),
        ("Up", .upArrow, .keyboardUpArrow), ("Down", .downArrow, .keyboardDownArrow),
        ("Home", .home, .keyboardHome), ("End", .end, .keyboardEnd),
        ("PageUp", .pageUp, .keyboardPageUp), ("PageDown", .pageDown, .keyboardPageDown)
    ]

    var serialized: String {
        var parts: [String] = []
        if modifiers.contains(.command) { parts.append("CmdOrCtrl") }
        if modifiers.contains(.control) { parts.append("Control") }
        if modifiers.contains(.option) { parts.append("Alt") }
        if modifiers.contains(.shift) { parts.append("Shift") }
        parts.append(name)
        return parts.joined(separator: "+")
    }

    init?(_ text: String) {
        guard text.count <= 128, !text.contains(where: { $0.isNewline }) else { return nil }
        var value = text.trimmingCharacters(in: .whitespaces)
        if value == "+" || value.hasSuffix("++") {
            value.removeLast()
            value += "OemPlus"
        }
        let parts = value.components(separatedBy: "+").map { $0.trimmingCharacters(in: .whitespaces).lowercased() }
        guard let base = parts.last else { return nil }
        var flags: EventModifiers = []
        for part in parts.dropLast() {
            let flag: EventModifiers
            switch part {
            case "cmdorctrl", "cmd", "command", "meta": flag = .command
            case "ctrl", "control": flag = .control
            case "alt", "option", "opt": flag = .option
            case "shift": flag = .shift
            default: return nil
            }
            guard !flags.contains(flag) else { return nil }
            flags.insert(flag)
        }
        self.init(base: base, modifiers: flags)
    }

    init?(characters: String, code: UIKeyboardHIDUsage, flags: UIKeyModifierFlags) {
        let base: String
        if let named = Self.special.first(where: { $0.code == code }) { base = named.name }
        else if code == .keypadEnter || Self.enterInputs.contains(characters) { base = "Enter" }
        else if (UIKeyboardHIDUsage.keyboardF1.rawValue...UIKeyboardHIDUsage.keyboardF12.rawValue).contains(code.rawValue) {
            base = "F\(code.rawValue - UIKeyboardHIDUsage.keyboardF1.rawValue + 1)"
        } else { base = characters }
        var modifiers: EventModifiers = []
        if flags.contains(.command) { modifiers.insert(.command) }
        if flags.contains(.control) { modifiers.insert(.control) }
        if flags.contains(.alternate) { modifiers.insert(.option) }
        if flags.contains(.shift) { modifiers.insert(.shift) }
        self.init(base: base.lowercased(), modifiers: modifiers)
    }

    private init?(base: String, modifiers: EventModifiers) {
        self.modifiers = modifiers
        let aliases = ["return": "enter", "backspace": "back", "esc": "escape", "+": "oemplus"]
        let token = aliases[base] ?? base
        if let named = Self.special.first(where: { $0.name.lowercased() == token }) {
            name = named.name
            key = named.key
        } else if let symbol = Self.symbols.first(where: { $0.key.lowercased() == token || String($0.value) == token }) {
            name = symbol.key
            key = KeyEquivalent(symbol.value)
        } else if token.count == 1, let character = token.first, character.isASCII && character.isLetter {
            name = token.uppercased()
            key = KeyEquivalent(character)
        } else if (token.count == 1 || (token.count == 2 && token.first == "d")),
                  let character = token.last, character.isASCII && character.isNumber {
            name = "D\(character)"
            key = KeyEquivalent(character)
        } else if token.first == "f", let index = Int(token.dropFirst()), (1...12).contains(index),
                  let scalar = UnicodeScalar(0xF703 + index) {
            name = "F\(index)"
            key = KeyEquivalent(Character(scalar))
        } else { return nil }
    }
}
