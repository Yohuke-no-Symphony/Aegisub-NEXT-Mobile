import SwiftUI

@main
struct AegiNextMobileApp: App {
    var body: some Scene {
        WindowGroup {
            WorkbenchView()
                .preferredColorScheme(.dark)
        }
    }
}
