import Foundation

@MainActor
public final class AppState: ObservableObject {
    public static let maxInboxItems = 100

    @Published public private(set) var credentials: PairedDeviceCredentials?
    @Published public private(set) var relayStatusText: String = "Not checked"
    @Published public private(set) var notifications: [InboxNotificationItem] = []
    @Published public private(set) var isPairingInProgress: Bool = false
    @Published public private(set) var pairingSucceeded: Bool = false
    @Published public var selectedMessageId: String?
    @Published public var relayUrlInput: String = ""
    @Published public var statusMessage: String?

    private let credentialStore: CredentialStoring
    private let inboxStore: InboxStoring
    private let apiClient: RelayAPIClient
    private var lastRegisteredApnsToken: String?

    public init(
        credentialStore: CredentialStoring = KeychainCredentialStore(),
        inboxStore: InboxStoring = FileInboxStore(),
        apiClient: RelayAPIClient = RelayAPIClient()
    ) {
        self.credentialStore = credentialStore
        self.inboxStore = inboxStore
        self.apiClient = apiClient
        loadSavedCredentials()
        notifications = inboxStore.load(now: Date())
    }

    public var isPaired: Bool { credentials != nil }

    public func loadSavedCredentials() {
        do {
            credentials = try credentialStore.load()
            if let creds = credentials {
                relayUrlInput = creds.relayUrl
            }
        } catch {
            statusMessage = "Could not load saved pairing credentials from Keychain."
        }
    }

    public func registerApnsDeviceToken(_ hexToken: String) async {
        guard !hexToken.isEmpty, hexToken != lastRegisteredApnsToken else { return }
        lastRegisteredApnsToken = hexToken
        guard let creds = credentials else { return }
        try? await apiClient.updateApnsToken(credentials: creds, apnsDeviceToken: hexToken)
    }

    public func ingestNotification(_ item: InboxNotificationItem, now: Date = Date()) {
        guard !item.isExpired(at: now) else { return }

        // Deduplicate by messageId or notificationId
        guard !notifications.contains(where: {
            $0.messageId == item.messageId || $0.notificationId == item.notificationId
        }) else {
            return
        }

        var updated = notifications.filter { !$0.isExpired(at: now) }
        updated.insert(item, at: 0)
        updated.sort { $0.createdUtc > $1.createdUtc }
        if updated.count > Self.maxInboxItems {
            updated = Array(updated.prefix(Self.maxInboxItems))
        }
        notifications = updated
        inboxStore.save(updated)
    }

    public func pruneExpiredNotifications(now: Date = Date()) {
        let filtered = notifications.filter { !$0.isExpired(at: now) }
        if filtered.count != notifications.count {
            notifications = filtered
            inboxStore.save(filtered)
        }
    }

    public func markAsRead(messageId: String) {
        guard let index = notifications.firstIndex(where: { $0.messageId == messageId }) else { return }
        if !notifications[index].isRead {
            notifications[index].isRead = true
            inboxStore.save(notifications)
        }
    }

    public func deleteNotification(at offsets: IndexSet) {
        notifications.remove(atOffsets: offsets)
        inboxStore.save(notifications)
    }

    public func clearInbox() {
        selectedMessageId = nil
        notifications.removeAll()
        inboxStore.save([])
    }

    public func checkRelayHealth() async {
        let target = relayUrlInput.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !target.isEmpty else {
            relayStatusText = "Enter a Relay URL"
            return
        }

        do {
            let health = try await apiClient.checkHealth(relayBaseUrl: target)
            relayStatusText = "\(health.status.capitalized) (\(health.downstreamProvider))"
        } catch {
            relayStatusText = error.localizedDescription
        }
    }

    public func completePairing(rawPayload: String, iosDeviceName: String) async {
        isPairingInProgress = true
        pairingSucceeded = false
        defer { isPairingInProgress = false }

        do {
            let parsed = try PairingPayloadParser.parse(qrOrJsonString: rawPayload)
            let response = try await apiClient.completePairing(
                payload: parsed,
                iosDeviceName: iosDeviceName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "iPhone" : iosDeviceName.trimmingCharacters(in: .whitespacesAndNewlines),
                apnsDeviceToken: lastRegisteredApnsToken
            )

            try persistCompletedPairing(response: response, relayUrl: parsed.relayUrl)
        } catch {
            statusMessage = error.localizedDescription
        }
    }

    public func completeManualCodePairing(relayBaseUrl: String, manualCode: String, iosDeviceName: String) async {
        isPairingInProgress = true
        pairingSucceeded = false
        defer { isPairingInProgress = false }

        let trimmedCode = manualCode.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmedCode.count == 8 else {
            statusMessage = "Enter the 8-character manual pairing code from Synora Windows."
            return
        }

        do {
            let response = try await apiClient.completePairingWithManualCode(
                relayBaseUrl: relayBaseUrl,
                manualCode: trimmedCode,
                iosDeviceName: iosDeviceName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "iPhone" : iosDeviceName.trimmingCharacters(in: .whitespacesAndNewlines),
                apnsDeviceToken: lastRegisteredApnsToken
            )

            try persistCompletedPairing(
                response: response,
                relayUrl: relayBaseUrl.trimmingCharacters(in: .whitespacesAndNewlines)
            )
        } catch {
            statusMessage = error.localizedDescription
        }
    }

    public func refreshPairedDeviceStatus() async {
        guard let creds = credentials else { return }
        do {
            let summary = try await apiClient.fetchPairedDeviceSummary(credentials: creds)
            if summary.isPaired {
                relayStatusText = "Connected (\(summary.pairedDeviceName ?? creds.pairedWindowsDeviceName))"
            } else {
                relayStatusText = "Peer disconnected or revoked"
            }
        } catch {
            relayStatusText = error.localizedDescription
        }
    }

    public func unpair() async {
        if let creds = credentials {
            try? await apiClient.revokeDevice(credentials: creds)
        }
        try? credentialStore.clear()
        credentials = nil
        relayStatusText = "Not checked"
        clearInbox()
        statusMessage = "Unpaired and removed credentials from Keychain."
    }

    private func persistCompletedPairing(response: CompletePairingResponseDTO, relayUrl: String) throws {
        let saved = PairedDeviceCredentials(
            iosDeviceId: response.iosDeviceId,
            iosDeviceName: response.iosDeviceName,
            pairedWindowsDeviceId: response.pairedWindowsDeviceId,
            pairedWindowsDeviceName: response.pairedWindowsDeviceName,
            relayUrl: relayUrl,
            accessToken: response.accessToken
        )

        try credentialStore.save(saved)
        credentials = saved
        relayUrlInput = saved.relayUrl
        pairingSucceeded = true
        statusMessage = "Paired with \(saved.pairedWindowsDeviceName)."
    }
}
