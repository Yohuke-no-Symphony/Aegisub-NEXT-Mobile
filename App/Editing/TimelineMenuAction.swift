import UIKit

struct TimelineMenuAction {
    let title: String
    let symbol: String
    var enabled = true
    var destructive = false
    let perform: () -> Void

    @MainActor func menuItem() -> UIAction {
        var attributes: UIMenuElement.Attributes = []
        if !enabled { attributes.insert(.disabled) }
        if destructive { attributes.insert(.destructive) }
        return UIAction(title: title, image: UIImage(systemName: symbol), attributes: attributes) { _ in perform() }
    }

    @MainActor func accessibilityItem() -> UIAccessibilityCustomAction? {
        guard enabled else { return nil }
        return UIAccessibilityCustomAction(name: title, actionHandler: { _ in
            perform()
            return true
        })
    }
}
