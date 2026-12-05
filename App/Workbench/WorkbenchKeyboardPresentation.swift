import GameController
import Observation
import UIKit

@Observable @MainActor
final class WorkbenchKeyboardPresentation: NSObject {
    private(set) var isConnected = UIDevice.current.userInterfaceIdiom == .pad && GCKeyboard.coalesced != nil
    private weak var window: UIWindow?

    func attach(to next: UIWindow?) {
        guard next !== window else { return }
        NotificationCenter.default.removeObserver(self)
        window = next
        guard let next, next.traitCollection.userInterfaceIdiom == .pad else {
            isConnected = false
            return
        }
        for name in [Notification.Name.GCKeyboardDidConnect, .GCKeyboardDidDisconnect] {
            NotificationCenter.default.addObserver(self, selector: #selector(connectionChanged), name: name, object: nil)
        }
        NotificationCenter.default.addObserver(self, selector: #selector(refresh), name: UIScene.didActivateNotification,
                                               object: next.windowScene)
        refresh()
    }

    @objc private nonisolated func connectionChanged() {
        Task { @MainActor [weak self] in self?.refresh() }
    }

    @objc private func refresh() {
        isConnected = window?.traitCollection.userInterfaceIdiom == .pad && GCKeyboard.coalesced != nil
    }
}
