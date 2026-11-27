import Foundation

public struct InboxNotificationItem: Codable, Equatable, Identifiable, Sendable {
    public let messageId: String
    public let notificationId: String
    public let sourceAppName: String
    public let sourceAppId: String?
    public let title: String?
    public let body: String?
    public let createdUtc: Date
    public let receivedUtc: Date
    public let expiresUtc: Date
    public var isRead: Bool

    public var id: String { messageId }

    public var displayTitle: String {
        if let t = title?.trimmingCharacters(in: .whitespacesAndNewlines), !t.isEmpty {
            return t
        }
        return sourceAppName
    }

    public var displayBody: String {
        if let b = body?.trimmingCharacters(in: .whitespacesAndNewlines), !b.isEmpty {
            return b
        }
        return "(No message content)"
    }

    public func isExpired(at date: Date = Date()) -> Bool {
        date >= expiresUtc
    }

    /// Parses an APNs remote notification userInfo dictionary into an InboxNotificationItem.
    /// Returns nil for malformed or already-expired payloads.
    public static func fromApnsUserInfo(
        _ userInfo: [AnyHashable: Any],
        now: Date = Date()
    ) -> InboxNotificationItem? {
        guard let synora = userInfo["synora"] as? [AnyHashable: Any],
              let messageId = synora["mid"] as? String,
              let notificationId = synora["nid"] as? String,
              !messageId.isEmpty,
              !notificationId.isEmpty else {
            return nil
        }

        let createdUtc = (synora["createdUtc"] as? String).flatMap { SynoraISO8601.parse($0) } ?? now
        let expiresUtc = (synora["expiresUtc"] as? String).flatMap { SynoraISO8601.parse($0) } ?? now.addingTimeInterval(86_400)

        guard now < expiresUtc else {
            return nil
        }

        let aps = userInfo["aps"] as? [AnyHashable: Any]
        let title: String?
        let body: String?
        if let alert = aps?["alert"] as? [AnyHashable: Any] {
            title = alert["title"] as? String
            body = alert["body"] as? String
        } else if let alertText = aps?["alert"] as? String {
            title = nil
            body = alertText
        } else {
            title = nil
            body = nil
        }
        let appName = (synora["app"] as? String) ?? "Windows"
        let appId = synora["appId"] as? String

        return InboxNotificationItem(
            messageId: messageId,
            notificationId: notificationId,
            sourceAppName: appName,
            sourceAppId: appId,
            title: title,
            body: body,
            createdUtc: createdUtc,
            receivedUtc: now,
            expiresUtc: expiresUtc,
            isRead: false
        )
    }
}
