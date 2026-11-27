import Foundation
import UserNotifications

#if canImport(UIKit)
import UIKit
#endif

public enum NotificationAuthorizationStatus: String, Sendable {
    case notDetermined = "Not Requested"
    case authorized = "Authorized"
    case denied = "Denied"
    case provisional = "Provisional"
    case ephemeral = "Ephemeral"
    case unknown = "Unknown"
}

/// Manages iOS UserNotifications permissions, foreground banner presentation, tap handling,
/// cold-launch event buffering, and APNs device token callbacks without logging tokens or contents.
@MainActor
public final class NotificationManager: NSObject, ObservableObject, UNUserNotificationCenterDelegate {
    @Published public private(set) var authorizationStatus: NotificationAuthorizationStatus = .notDetermined
    @Published public private(set) var apnsRegistrationState: String = "Not Registered"
    @Published public private(set) var apnsRegistrationNote: String = "APNs device registration requires Apple Developer signing on a physical iPhone."

    public var onApnsDeviceTokenReceived: ((String) -> Void)? {
        didSet {
            if let token = pendingApnsToken, let handler = onApnsDeviceTokenReceived {
                pendingApnsToken = nil
                handler(token)
            }
        }
    }

    public var onRemoteNotificationReceived: ((InboxNotificationItem) -> Void)? {
        didSet {
            if let handler = onRemoteNotificationReceived, !pendingReceivedItems.isEmpty {
                let items = pendingReceivedItems
                pendingReceivedItems.removeAll()
                items.forEach { handler($0) }
            }
        }
    }

    public var onNotificationTapped: ((String) -> Void)? {
        didSet {
            if let messageId = pendingTappedMessageId, let handler = onNotificationTapped {
                pendingTappedMessageId = nil
                handler(messageId)
            }
        }
    }

    private var pendingApnsToken: String?
    private var pendingReceivedItems: [InboxNotificationItem] = []
    private var pendingTappedMessageId: String?

    public override init() {
        super.init()
        UNUserNotificationCenter.current().delegate = self
    }

    public func refreshAuthorizationStatus() async {
        let settings = await UNUserNotificationCenter.current().notificationSettings()
        authorizationStatus = mapStatus(settings.authorizationStatus)
        if authorizationStatus == .authorized
            || authorizationStatus == .provisional
            || authorizationStatus == .ephemeral {
            requestApnsRegistrationIfSupported()
        }
    }

    public func requestAuthorization() async -> Bool {
        do {
            let granted = try await UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge])
            await refreshAuthorizationStatus()
            return granted
        } catch {
            await refreshAuthorizationStatus()
            return false
        }
    }

    public func requestApnsRegistrationIfSupported() {
        #if canImport(UIKit) && !targetEnvironment(simulator)
        UIApplication.shared.registerForRemoteNotifications()
        if apnsRegistrationState != "Registered" {
            apnsRegistrationState = "Registering"
            apnsRegistrationNote = "Requested APNs remote notification registration from iOS."
        }
        #else
        apnsRegistrationState = "Unavailable (Simulator/Host)"
        apnsRegistrationNote = "APNs registration is unavailable in Simulator or non-UIKit environments."
        #endif
    }

    public func handleDidRegisterForRemoteNotifications(deviceTokenData: Data) {
        let hexToken = deviceTokenData.map { String(format: "%02x", $0) }.joined()
        guard !hexToken.isEmpty else { return }
        apnsRegistrationState = "Registered"
        apnsRegistrationNote = "Registered with APNs."
        if let handler = onApnsDeviceTokenReceived {
            handler(hexToken)
        } else {
            pendingApnsToken = hexToken
        }
    }

    public func handleDidFailToRegisterForRemoteNotifications(error: Error) {
        apnsRegistrationState = "Failed"
        apnsRegistrationNote = "APNs registration failed: \(error.localizedDescription)"
    }

    public nonisolated func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        willPresent notification: UNNotification
    ) async -> UNNotificationPresentationOptions {
        let userInfo = notification.request.content.userInfo
        if let item = InboxNotificationItem.fromApnsUserInfo(userInfo) {
            await MainActor.run {
                deliverReceivedItem(item)
            }
        }
        return [.banner, .sound, .badge]
    }

    public nonisolated func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        didReceive response: UNNotificationResponse
    ) async {
        let userInfo = response.notification.request.content.userInfo
        if let item = InboxNotificationItem.fromApnsUserInfo(userInfo) {
            await MainActor.run {
                deliverReceivedItem(item)
                deliverTappedMessage(item.messageId)
            }
        }
    }

    private func deliverReceivedItem(_ item: InboxNotificationItem) {
        if let handler = onRemoteNotificationReceived {
            handler(item)
        } else {
            pendingReceivedItems.append(item)
        }
    }

    private func deliverTappedMessage(_ messageId: String) {
        if let handler = onNotificationTapped {
            handler(messageId)
        } else {
            pendingTappedMessageId = messageId
        }
    }

    private func mapStatus(_ status: UNAuthorizationStatus) -> NotificationAuthorizationStatus {
        switch status {
        case .notDetermined: return .notDetermined
        case .authorized: return .authorized
        case .denied: return .denied
        case .provisional: return .provisional
        case .ephemeral: return .ephemeral
        @unknown default: return .unknown
        }
    }
}
