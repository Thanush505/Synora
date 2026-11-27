import Foundation
import Security

public enum KeychainStoreError: Error, Equatable {
    case encodingFailed
    case unexpectedStatus(OSStatus)
}

/// Abstraction over secure credential storage to allow deterministic unit testing without iOS Keychain entitlements.
public protocol CredentialStoring: Sendable {
    func save(_ credentials: PairedDeviceCredentials) throws
    func load() throws -> PairedDeviceCredentials?
    func clear() throws
}

/// Stores paired device credentials in Apple Keychain using kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
/// so background notification extensions can read credentials after first boot unlock without iCloud backup.
public final class KeychainCredentialStore: CredentialStoring, @unchecked Sendable {
    private let service: String
    private let account: String

    public init(service: String = "com.synora.ios.credentials", account: String = "paired-device") {
        self.service = service
        self.account = account
    }

    public func save(_ credentials: PairedDeviceCredentials) throws {
        let data = try JSONEncoder().encode(credentials)
        try clear()

        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly,
            kSecValueData as String: data
        ]

        let status = SecItemAdd(query as CFDictionary, nil)
        guard status == errSecSuccess else {
            throw KeychainStoreError.unexpectedStatus(status)
        }
    }

    public func load() throws -> PairedDeviceCredentials? {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]

        var item: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &item)
        if status == errSecItemNotFound {
            return nil
        }
        guard status == errSecSuccess, let data = item as? Data else {
            throw KeychainStoreError.unexpectedStatus(status)
        }

        return try JSONDecoder().decode(PairedDeviceCredentials.self, from: data)
    }

    public func clear() throws {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account
        ]

        let status = SecItemDelete(query as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else {
            throw KeychainStoreError.unexpectedStatus(status)
        }
    }
}
