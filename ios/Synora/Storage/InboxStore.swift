import Foundation

public protocol InboxStoring: Sendable {
    func load(now: Date) -> [InboxNotificationItem]
    func save(_ items: [InboxNotificationItem])
}

/// Persistent local JSON inbox store in Application Support with file-level data protection,
/// deduplication, expiry pruning, bounded capacity, and corrupt-file `.corrupt` backup recovery.
public final class FileInboxStore: InboxStoring, @unchecked Sendable {
    private let fileUrl: URL
    public let maxItems: Int

    public init(fileUrl: URL? = nil, maxItems: Int = 100) {
        self.maxItems = max(1, maxItems)
        if let explicit = fileUrl {
            self.fileUrl = explicit
        } else {
            let appSupport = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
                ?? FileManager.default.temporaryDirectory
            self.fileUrl = appSupport
                .appendingPathComponent("Synora", isDirectory: true)
                .appendingPathComponent("inbox.json")
        }
    }

    public func load(now: Date = Date()) -> [InboxNotificationItem] {
        guard FileManager.default.fileExists(atPath: fileUrl.path) else {
            return []
        }

        do {
            let data = try Data(contentsOf: fileUrl)
            let decoder = SynoraISO8601.makeJSONDecoder()
            let decoded = try decoder.decode([InboxNotificationItem].self, from: data)
            return normalize(decoded, now: now)
        } catch {
            backupCorruptFile()
            return []
        }
    }

    public func save(_ items: [InboxNotificationItem]) {
        let dir = fileUrl.deletingLastPathComponent()
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)

        let bounded = Array(items.sorted { $0.createdUtc > $1.createdUtc }.prefix(maxItems))
        let encoder = SynoraISO8601.makeJSONEncoder()
        guard let data = try? encoder.encode(bounded) else {
            return
        }

        try? data.write(
            to: fileUrl,
            options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication]
        )
    }

    private func normalize(_ items: [InboxNotificationItem], now: Date) -> [InboxNotificationItem] {
        let nonExpiredSorted = items
            .filter { !$0.isExpired(at: now) }
            .sorted { $0.createdUtc > $1.createdUtc }

        var seenMessageIds = Set<String>()
        var seenNotificationIds = Set<String>()
        var unique: [InboxNotificationItem] = []

        for item in nonExpiredSorted {
            guard !seenMessageIds.contains(item.messageId),
                  !seenNotificationIds.contains(item.notificationId) else {
                continue
            }
            seenMessageIds.insert(item.messageId)
            seenNotificationIds.insert(item.notificationId)
            unique.append(item)
            if unique.count >= maxItems {
                break
            }
        }

        return unique
    }

    private func backupCorruptFile() {
        let backupUrl = fileUrl.appendingPathExtension("corrupt")
        try? FileManager.default.removeItem(at: backupUrl)
        try? FileManager.default.moveItem(at: fileUrl, to: backupUrl)
    }
}
