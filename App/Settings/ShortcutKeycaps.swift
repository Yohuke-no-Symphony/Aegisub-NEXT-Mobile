import SwiftUI

struct ShortcutKeycaps: View {
    let gesture: String

    var body: some View {
        if let binding = MobileShortcut.parse(gesture) {
            let keys = Self.labels(key: binding.key, modifiers: binding.modifiers)
            WorkbenchFlowLayout(horizontalSpacing: 4, verticalSpacing: 4) {
                ForEach(keys.indices, id: \.self) { index in
                    HStack(spacing: 4) {
                        if index > 0 {
                            Text(verbatim: "+").foregroundStyle(.secondary)
                        }
                        Text(verbatim: keys[index].text)
                            .fontWeight(.medium)
                            .padding(.horizontal, 5)
                            .padding(.vertical, 2)
                            .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 4))
                            .overlay {
                                RoundedRectangle(cornerRadius: 4)
                                    .strokeBorder(WorkbenchTheme.separator, lineWidth: 1)
                            }
                    }
                    .fixedSize()
                }
            }
            .font(.footnote.monospaced())
            .foregroundStyle(.primary)
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(Text(verbatim: keys.map(\.name).joined(separator: " + ")))
        } else if gesture.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            Text("已禁用").font(.footnote).foregroundStyle(.secondary)
        } else {
            Text("此设备不支持此快捷键").font(.footnote).foregroundStyle(.secondary)
        }
    }

    private static let modifierLabels: [(flag: EventModifiers, text: String, name: String)] = [
        (.command, "⌘ cmd", "Command"), (.control, "⌃ ctrl", "Control"),
        (.option, "⌥ opt", "Option"), (.shift, "⇧ shift", "Shift")
    ]

    private static let namedKeys: [Character: (text: String, name: String)] = [
        KeyEquivalent.return.character: ("Enter", "Enter"),
        KeyEquivalent.space.character: ("Space", "Space"),
        KeyEquivalent.tab.character: ("Tab", "Tab"),
        KeyEquivalent.delete.character: ("Backspace", "Backspace"),
        KeyEquivalent.deleteForward.character: ("Delete", "Forward Delete"),
        KeyEquivalent.escape.character: ("Esc", "Escape"),
        KeyEquivalent.leftArrow.character: ("←", "Left Arrow"),
        KeyEquivalent.rightArrow.character: ("→", "Right Arrow"),
        KeyEquivalent.upArrow.character: ("↑", "Up Arrow"),
        KeyEquivalent.downArrow.character: ("↓", "Down Arrow"),
        KeyEquivalent.home.character: ("Home", "Home"),
        KeyEquivalent.end.character: ("End", "End"),
        KeyEquivalent.pageUp.character: ("Page Up", "Page Up"),
        KeyEquivalent.pageDown.character: ("Page Down", "Page Down")
    ]

    static func labels(key: KeyEquivalent, modifiers: EventModifiers) -> [(text: String, name: String)] {
        var labels = modifierLabels.filter { modifiers.contains($0.flag) }.map { (text: $0.text, name: $0.name) }
        let character = key.character
        if let named = namedKeys[character] {
            labels.append(named)
        } else {
            let text: String
            if let scalar = character.unicodeScalars.first, (0xF704...0xF70F).contains(scalar.value) {
                text = "F\(scalar.value - 0xF703)"
            } else {
                text = character == "=" ? "+" : character.uppercased()
            }
            labels.append((text, text))
        }
        return labels
    }
}
