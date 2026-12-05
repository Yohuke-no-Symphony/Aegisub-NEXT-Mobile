import SwiftUI

@main
struct AegiNextMobileApp: App {
    private let settings = MobileSettings.shared

    var body: some Scene {
        WindowGroup {
            WorkbenchView()
                .tint(WorkbenchTheme.accent)
                .environment(\.locale, settings.locale)
                .preferredColorScheme(settings.appearance.scheme)
        }
    }
}
