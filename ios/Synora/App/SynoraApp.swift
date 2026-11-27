import SwiftUI

#if canImport(UIKit)
import UIKit

final class SynoraAppDelegate: NSObject, UIApplicationDelegate {
    weak var notificationManager: NotificationManager?

    func application(
        _ application: UIApplication,
        didRegisterForRemoteNotificationsWithDeviceToken deviceToken: Data
    ) {
        Task { @MainActor in
            notificationManager?.handleDidRegisterForRemoteNotifications(deviceTokenData: deviceToken)
        }
    }

    func application(
        _ application: UIApplication,
        didFailToRegisterForRemoteNotificationsWithError error: Error
    ) {
        Task { @MainActor in
            notificationManager?.handleDidFailToRegisterForRemoteNotifications(error: error)
        }
    }
}
#endif

@main
struct SynoraApp: App {
    #if canImport(UIKit)
    @UIApplicationDelegateAdaptor(SynoraAppDelegate.self) private var appDelegate
    #endif
    @Environment(\.scenePhase) private var scenePhase
    @StateObject private var appState = AppState()
    @StateObject private var notificationManager = NotificationManager()

    var body: some Scene {
        WindowGroup {
            ContentView()
                .environmentObject(appState)
                .environmentObject(notificationManager)
                .task {
                    #if canImport(UIKit)
                    appDelegate.notificationManager = notificationManager
                    #endif
                    notificationManager.onApnsDeviceTokenReceived = { token in
                        Task { await appState.registerApnsDeviceToken(token) }
                    }
                    notificationManager.onRemoteNotificationReceived = { item in
                        appState.ingestNotification(item)
                    }
                    notificationManager.onNotificationTapped = { messageId in
                        appState.markAsRead(messageId: messageId)
                        appState.selectedMessageId = messageId
                    }
                    await notificationManager.refreshAuthorizationStatus()
                }
                .onChange(of: scenePhase) { _, newPhase in
                    if newPhase == .active {
                        appState.pruneExpiredNotifications()
                        Task { await notificationManager.refreshAuthorizationStatus() }
                    }
                }
        }
    }
}
