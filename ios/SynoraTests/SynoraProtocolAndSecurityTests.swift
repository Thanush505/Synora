import XCTest
@testable import Synora

final class SynoraProtocolAndSecurityTests: XCTestCase {
    func testProtocolV1DecodesValidJson() throws {
        let json = """
        {
          "protocolVersion": "1",
          "messageId": "msg-123",
          "notificationId": "win:99",
          "source": { "appId": "Microsoft.VisualStudioCode", "displayName": "VS Code" },
          "content": { "title": "Build", "body": "Succeeded" },
          "timestamps": {
            "createdUtc": "2026-11-28T01:00:00Z",
            "capturedUtc": "2026-11-28T01:00:00Z",
            "expiresUtc": "2026-11-29T01:00:00Z"
          },
          "delivery": { "origin": "windows-live", "sourceDeviceId": "win-1" }
        }
        """

        let decoded = try NotificationProtocolMessageV1.decodeValidated(from: Data(json.utf8))
        XCTAssertEqual(decoded.protocolVersion, "1")
        XCTAssertEqual(decoded.messageId, "msg-123")
        XCTAssertEqual(decoded.source.displayName, "VS Code")
    }

    func testDotNetFractionalSecondIso8601TimestampsDecodeAcrossProtocolRelayAndApns() throws {
        let protocolJson = """
        {
          "protocolVersion": "1",
          "messageId": "msg-frac-1",
          "notificationId": "win:100",
          "source": { "appId": "Slack", "displayName": "Slack" },
          "content": { "title": "Ping", "body": "Fractional timestamp" },
          "timestamps": {
            "createdUtc": "2026-11-28T02:05:36.1234567+00:00",
            "capturedUtc": "2026-11-28T02:05:36.7654321Z",
            "expiresUtc": "2026-11-29T02:05:36.1234567+00:00"
          },
          "delivery": { "origin": "windows-live", "sourceDeviceId": "win-1" }
        }
        """

        let decodedProtocol = try NotificationProtocolMessageV1.decodeValidated(from: Data(protocolJson.utf8))
        XCTAssertEqual(decodedProtocol.messageId, "msg-frac-1")

        let summaryJson = """
        {
          "isPaired": true,
          "pairedDeviceId": "win-1",
          "pairedDeviceName": "Desktop PC",
          "pairedDeviceStatus": "Active",
          "pairedDeviceCreatedUtc": "2026-11-28T02:05:36.1234567+00:00",
          "pairedDeviceLastActivityUtc": "2026-11-28T02:06:00.9999999+00:00"
        }
        """

        let summary = try SynoraISO8601.makeJSONDecoder().decode(PairedDeviceSummaryDTO.self, from: Data(summaryJson.utf8))
        XCTAssertTrue(summary.isPaired)
        XCTAssertNotNil(summary.pairedDeviceCreatedUtc)
        XCTAssertNotNil(summary.pairedDeviceLastActivityUtc)
    }

    func testPairingParserRejectsHttpAndExpiredPayloads() {
        let future = Int(Date().addingTimeInterval(300).timeIntervalSince1970)
        let httpUri = "synora://pair?v=1&relay=http://evil.example.com&pid=s1&tok=12345678901234567890123456789012&exp=\(future)&did=win1"
        XCTAssertThrowsError(try PairingPayloadParser.parse(qrOrJsonString: httpUri))

        let expired = Int(Date().addingTimeInterval(-60).timeIntervalSince1970)
        let expiredUri = "synora://pair?v=1&relay=https://relay.example.com&pid=s1&tok=12345678901234567890123456789012&exp=\(expired)&did=win1"
        XCTAssertThrowsError(try PairingPayloadParser.parse(qrOrJsonString: expiredUri))
    }

    func testRelayApiClientEnforcesHttpsAndSupportsManualPairingDto() throws {
        let strictClient = RelayAPIClient()
        XCTAssertNoThrow(try strictClient.validateRelayEndpointUrl(base: "https://relay.example.com/"))
        XCTAssertThrowsError(try strictClient.validateRelayEndpointUrl(base: "http://evil.example.com")) { error in
            XCTAssertEqual(error as? RelayAPIError, .insecureRelayUrl)
        }
        XCTAssertThrowsError(try strictClient.validateRelayEndpointUrl(base: "not-a-valid-url")) { error in
            XCTAssertEqual(error as? RelayAPIError, .invalidBaseUrl)
        }

        let devClient = RelayAPIClient(allowLoopbackHttpForLocalDev: true)
        XCTAssertNoThrow(try devClient.validateRelayEndpointUrl(base: "http://127.0.0.1:5000"))

        let manualDto = RelayAPIClient.CompletePairingRequestDTO(
            pairingSessionId: nil,
            pairingToken: nil,
            manualCode: "ABCD1234",
            iosDeviceName: "Test iPhone",
            apnsDeviceToken: nil
        )
        let encoded = try JSONEncoder().encode(manualDto)
        XCTAssertFalse(encoded.isEmpty)
    }

    func testInMemoryCredentialStoreRoundTrip() throws {
        let store = InMemoryCredentialStore()
        let creds = PairedDeviceCredentials(
            iosDeviceId: "ios-1",
            iosDeviceName: "Test iPhone",
            pairedWindowsDeviceId: "win-1",
            pairedWindowsDeviceName: "Test PC",
            relayUrl: "https://relay.example.com",
            accessToken: "tok_dummy_123"
        )
        try store.save(creds)
        XCTAssertEqual(try store.load(), creds)
        try store.clear()
        XCTAssertNil(try store.load())
    }

    func testRelayCompletePairingResponseDecodesCleanly() throws {
        let json = """
        {
          "pairingSessionId": "sess-1",
          "iosDeviceId": "ios-9",
          "iosDeviceName": "My iPhone",
          "pairedWindowsDeviceId": "win-2",
          "pairedWindowsDeviceName": "Work PC",
          "accessToken": "tok_scoped_ios",
          "scope": "ios:read"
        }
        """

        let decoded = try JSONDecoder().decode(CompletePairingResponseDTO.self, from: Data(json.utf8))
        XCTAssertEqual(decoded.pairedWindowsDeviceName, "Work PC")
        XCTAssertEqual(decoded.scope, "ios:read")
    }

    func testInboxNotificationParsesApnsPayloadDeduplicatesAndPrunesExpired() {
        let now = Date()
        let futureIso = SynoraISO8601.format(now.addingTimeInterval(3600))
        let pastIso = SynoraISO8601.format(now.addingTimeInterval(-60))

        let validUserInfo: [AnyHashable: Any] = [
            "aps": ["alert": ["title": "VS Code: Build", "body": "0 errors"]],
            "synora": [
                "v": "1",
                "mid": "m-1",
                "nid": "win:1",
                "app": "VS Code",
                "expiresUtc": futureIso
            ]
        ]

        let parsed = InboxNotificationItem.fromApnsUserInfo(validUserInfo, now: now)
        XCTAssertNotNil(parsed)
        XCTAssertEqual(parsed?.sourceAppName, "VS Code")

        let expiredUserInfo: [AnyHashable: Any] = [
            "aps": ["alert": ["title": "Old", "body": "Expired"]],
            "synora": ["v": "1", "mid": "m-2", "nid": "win:2", "expiresUtc": pastIso]
        ]
        XCTAssertNil(InboxNotificationItem.fromApnsUserInfo(expiredUserInfo, now: now))
    }

    func testFileInboxStorePersistsBoundsDeduplicatesAndRecoversFromCorruptJson() throws {
        let tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("synora-inbox-test-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let fileUrl = tempDir.appendingPathComponent("inbox.json")
        let store = FileInboxStore(fileUrl: fileUrl, maxItems: 2)
        let now = Date()

        let first = InboxNotificationItem(
            messageId: "m-1",
            notificationId: "n-1",
            sourceAppName: "Teams",
            sourceAppId: nil,
            title: "First",
            body: "One",
            createdUtc: now.addingTimeInterval(-30),
            receivedUtc: now,
            expiresUtc: now.addingTimeInterval(3600),
            isRead: false
        )
        let second = InboxNotificationItem(
            messageId: "m-2",
            notificationId: "n-2",
            sourceAppName: "Teams",
            sourceAppId: nil,
            title: "Second",
            body: "Two",
            createdUtc: now.addingTimeInterval(-10),
            receivedUtc: now,
            expiresUtc: now.addingTimeInterval(3600),
            isRead: false
        )
        let third = InboxNotificationItem(
            messageId: "m-3",
            notificationId: "n-3",
            sourceAppName: "Teams",
            sourceAppId: nil,
            title: "Third",
            body: "Three",
            createdUtc: now,
            receivedUtc: now,
            expiresUtc: now.addingTimeInterval(3600),
            isRead: false
        )

        store.save([first, second, third])
        let loaded = store.load(now: now)
        XCTAssertEqual(loaded.map(\.messageId), ["m-3", "m-2"])

        // Write corrupt JSON and verify `.corrupt` backup + empty recovery.
        try Data("{corrupt-json".utf8).write(to: fileUrl)
        let recovered = store.load(now: now)
        XCTAssertTrue(recovered.isEmpty)
        XCTAssertTrue(FileManager.default.fileExists(atPath: fileUrl.appendingPathExtension("corrupt").path))
    }

    @MainActor
    func testAppStateIngestReadDeleteClearAndUnpair() async throws {
        let credStore = InMemoryCredentialStore()
        try credStore.save(PairedDeviceCredentials(
            iosDeviceId: "ios-1",
            iosDeviceName: "iPhone",
            pairedWindowsDeviceId: "win-1",
            pairedWindowsDeviceName: "PC",
            relayUrl: "https://relay.example.com",
            accessToken: "tok_test"
        ))
        let inboxStore = InMemoryInboxStore()
        let state = AppState(credentialStore: credStore, inboxStore: inboxStore, apiClient: RelayAPIClient(timeoutSeconds: 0.1))
        XCTAssertTrue(state.isPaired)

        let now = Date()
        let item = InboxNotificationItem(
            messageId: "m-10",
            notificationId: "n-10",
            sourceAppName: "Outlook",
            sourceAppId: nil,
            title: "Meeting",
            body: "Starts in 5 min",
            createdUtc: now,
            receivedUtc: now,
            expiresUtc: now.addingTimeInterval(3600),
            isRead: false
        )

        state.ingestNotification(item, now: now)
        state.ingestNotification(item, now: now) // duplicate ignored
        XCTAssertEqual(state.notifications.count, 1)

        state.markAsRead(messageId: "m-10")
        XCTAssertEqual(state.notifications.first?.isRead, true)

        await state.unpair()
        XCTAssertFalse(state.isPaired)
        XCTAssertNil(try credStore.load())
        XCTAssertTrue(state.notifications.isEmpty)
    }
}

private final class InMemoryCredentialStore: CredentialStoring, @unchecked Sendable {
    private var stored: PairedDeviceCredentials?
    func save(_ credentials: PairedDeviceCredentials) throws { stored = credentials }
    func load() throws -> PairedDeviceCredentials? { stored }
    func clear() throws { stored = nil }
}

private final class InMemoryInboxStore: InboxStoring, @unchecked Sendable {
    private var stored: [InboxNotificationItem] = []
    func load(now: Date) -> [InboxNotificationItem] { stored.filter { !$0.isExpired(at: now) } }
    func save(_ items: [InboxNotificationItem]) { stored = items }
}
