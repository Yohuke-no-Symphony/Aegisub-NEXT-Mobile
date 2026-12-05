import Foundation

enum MobileShortcutMigration {
    private static let importAssID = 32

    static func resolve(_ source: [SettingsJSON], defaults: [SettingsJSON],
                        originalDesktopRows: [SettingsJSON]?) -> [SettingsJSON] {
        var rows = source
        let existing = Set(source.compactMap { $0["Command"]?.integer })
        if !existing.contains(MobileShortcut.previousFrame.rawValue) && !existing.contains(MobileShortcut.nextFrame.rawValue) {
            var restoredSeeks: [SettingsJSON] = []
            let commands: [(MobileShortcut, MobileShortcut)] = [(.seekBackward, .previousFrame), (.seekForward, .nextFrame)]
            for (seek, frame) in commands {
                guard let index = rows.firstIndex(where: { $0["Command"]?.integer == seek.rawValue }),
                      let gesture = rows[index]["Gesture"]?.text else { continue }
                let original = originalDesktopRows?.first { $0["Command"]?.integer == seek.rawValue }?["Gesture"]?.text
                    ?? frame.defaultGesture
                if originalDesktopRows != nil && !sameGesture(gesture, original) {
                    // The previous mobile settings UI edited these two desktop rows as frame commands.
                    let seekGesture = isLegacyArrow(original, frame: frame) ? "" : original
                    restoredSeeks.append(rows[index].replacing(["Gesture"], with: .string(seekGesture)))
                    rows[index] = rows[index].replacing(["Command"], with: .number(Double(frame.rawValue)))
                } else if isLegacyArrow(gesture, frame: frame) {
                    rows[index] = rows[index].replacing(["Gesture"], with: .string(""))
                }
            }
            if let originalDesktopRows {
                restoreSubtitleDetails(in: &rows, original: originalDesktopRows, defaults: defaults)
            }
            for row in restoredSeeks { appendIfAvailable(row, to: &rows) }
        }

        let present = Set(rows.compactMap { $0["Command"]?.integer })
        for row in defaults where row["Command"]?.integer.map({ !present.contains($0) }) == true {
            appendIfAvailable(row, to: &rows)
        }
        return rows
    }

    private static func isLegacyArrow(_ gesture: String, frame: MobileShortcut) -> Bool {
        gesture.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(frame.defaultGesture) == .orderedSame
    }

    private static func restoreSubtitleDetails(in rows: inout [SettingsJSON], original: [SettingsJSON],
                                               defaults: [SettingsJSON]) {
        guard let importIndex = rows.firstIndex(where: { $0["Command"]?.integer == importAssID }),
              let localGesture = rows[importIndex]["Gesture"]?.text else { return }
        let desktop = original.isEmpty ? defaults : original
        guard let importGesture = desktop.first(where: { $0["Command"]?.integer == importAssID })?["Gesture"]?.text,
              !sameGesture(importGesture, localGesture) else { return }

        // Older mobile builds stored the subtitle-details shortcut in the ASS import slot.
        let importRow = rows[importIndex]
        rows[importIndex] = importRow.replacing(["Gesture"], with: .string(""))
        let detailsID = MobileShortcut.subtitleDetails.rawValue
        let originalDetails = desktop.first { $0["Command"]?.integer == detailsID }?["Gesture"]?.text
        let detailsGesture = originalDetails.flatMap { $0.isEmpty ? nil : $0 } ?? localGesture
        if let detailsIndex = rows.firstIndex(where: { $0["Command"]?.integer == detailsID }) {
            if rows[detailsIndex]["Gesture"]?.text == "" {
                let candidate = rows[detailsIndex].replacing(["Gesture"], with: .string(detailsGesture))
                rows[detailsIndex] = availableBinding(candidate, among: rows)
            }
        } else {
            let candidate = importRow.replacing(["Command"], with: .number(Double(detailsID)))
                .replacing(["Gesture"], with: .string(detailsGesture))
            appendIfAvailable(candidate, to: &rows)
        }
        let restored = importRow.replacing(["Gesture"], with: .string(importGesture))
        rows[importIndex] = availableBinding(restored, among: rows)
    }

    private static func sameGesture(_ first: String, _ second: String) -> Bool {
        if let a = MobileShortcut.parse(first), let b = MobileShortcut.parse(second) {
            return a.key.character == b.key.character && a.modifiers == b.modifiers
        }
        return first.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(second.trimmingCharacters(in: .whitespaces)) == .orderedSame
    }

    private static func appendIfAvailable(_ row: SettingsJSON, to rows: inout [SettingsJSON]) {
        rows.append(availableBinding(row, among: rows))
    }

    private static func availableBinding(_ row: SettingsJSON, among rows: [SettingsJSON]) -> SettingsJSON {
        if let text = row["Gesture"]?.text, !text.isEmpty,
           rows.contains(where: { existing in
               guard let other = existing["Gesture"]?.text else { return false }
               return sameGesture(text, other)
           }) {
            return row.replacing(["Gesture"], with: .string(""))
        }
        return row
    }
}
