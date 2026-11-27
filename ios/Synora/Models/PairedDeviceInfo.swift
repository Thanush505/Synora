import Foundation

public struct PairedDeviceCredentials: Codable, Equatable, Sendable {
    public let iosDeviceId: String
    public let iosDeviceName: String
    public let pairedWindowsDeviceId: String
    public let pairedWindowsDeviceName: String
    public let relayUrl: String
    public let accessToken: String
    public let pairedAtUtc: Date

    public init(
        iosDeviceId: String,
        iosDeviceName: String,
        pairedWindowsDeviceId: String,
        pairedWindowsDeviceName: String,
        relayUrl: String,
        accessToken: String,
        pairedAtUtc: Date = Date()
    ) {
        self.iosDeviceId = iosDeviceId
        self.iosDeviceName = iosDeviceName
        self.pairedWindowsDeviceId = pairedWindowsDeviceId
        self.pairedWindowsDeviceName = pairedWindowsDeviceName
        self.relayUrl = relayUrl
        self.accessToken = accessToken
        self.pairedAtUtc = pairedAtUtc
    }
}
