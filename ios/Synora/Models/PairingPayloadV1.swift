import Foundation

public struct PairingPayloadV1: Codable, Equatable, Sendable {
    public let version: String
    public let relayUrl: String
    public let pairingSessionId: String
    public let pairingToken: String
    public let expiresUtc: Date
    public let sourceDeviceId: String
    public let sourceDeviceName: String
    public let manualCode: String?

    public func isExpired(at date: Date = Date()) -> Bool {
        date >= expiresUtc
    }
}

public enum PairingPayloadError: Error, Equatable, LocalizedError {
    case invalidSchemeOrFormat
    case unsupportedVersion(String)
    case insecureRelayUrl
    case missingRequiredFields
    case insufficientTokenEntropy
    case expired

    public var errorDescription: String? {
        switch self {
        case .invalidSchemeOrFormat:
            return "The pairing QR code or payload format is invalid."
        case .unsupportedVersion(let version):
            return "Unsupported pairing version '\(version)'."
        case .insecureRelayUrl:
            return "Relay URL must use HTTPS."
        case .missingRequiredFields:
            return "Pairing payload is missing required fields."
        case .insufficientTokenEntropy:
            return "Pairing token does not meet minimum security requirements."
        case .expired:
            return "This pairing code has expired. Generate a new one on your Windows PC."
        }
    }
}

public enum PairingPayloadParser {
    public static func parse(
        qrOrJsonString raw: String,
        now: Date = Date(),
        allowLoopbackHttpForLocalDev: Bool = false
    ) throws -> PairingPayloadV1 {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            throw PairingPayloadError.invalidSchemeOrFormat
        }

        let candidate: PairingPayloadV1
        if trimmed.hasPrefix("synora://pair") {
            candidate = try parseUri(trimmed)
        } else if trimmed.hasPrefix("{") {
            let decoder = SynoraISO8601.makeJSONDecoder()
            candidate = try decoder.decode(PairingPayloadV1.self, from: Data(trimmed.utf8))
        } else {
            throw PairingPayloadError.invalidSchemeOrFormat
        }

        try validate(candidate, now: now, allowLoopbackHttpForLocalDev: allowLoopbackHttpForLocalDev)
        return candidate
    }

    public static func validate(
        _ payload: PairingPayloadV1,
        now: Date = Date(),
        allowLoopbackHttpForLocalDev: Bool = false
    ) throws {
        guard payload.version == "1" else {
            throw PairingPayloadError.unsupportedVersion(payload.version)
        }

        guard let url = URL(string: payload.relayUrl),
              let scheme = url.scheme?.lowercased(),
              let host = url.host else {
            throw PairingPayloadError.insecureRelayUrl
        }

        let isHttps = scheme == "https"
        let isLocalLoopbackHttp = allowLoopbackHttpForLocalDev
            && scheme == "http"
            && (host == "127.0.0.1" || host == "localhost" || host == "::1")

        guard isHttps || isLocalLoopbackHttp else {
            throw PairingPayloadError.insecureRelayUrl
        }

        guard !payload.pairingSessionId.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              !payload.pairingToken.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              !payload.sourceDeviceId.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            throw PairingPayloadError.missingRequiredFields
        }

        guard payload.pairingToken.count >= 32 else {
            throw PairingPayloadError.insufficientTokenEntropy
        }

        guard !payload.isExpired(at: now) else {
            throw PairingPayloadError.expired
        }
    }

    private static func parseUri(_ uriString: String) throws -> PairingPayloadV1 {
        guard let components = URLComponents(string: uriString),
              let items = components.queryItems else {
            throw PairingPayloadError.invalidSchemeOrFormat
        }

        let map = Dictionary(uniqueKeysWithValues: items.compactMap { item in
            item.value.map { (item.name, $0) }
        })

        guard let version = map["v"],
              let relay = map["relay"],
              let sessionId = map["pid"],
              let token = map["tok"],
              let expStr = map["exp"],
              let expUnix = TimeInterval(expStr),
              let deviceId = map["did"] else {
            throw PairingPayloadError.missingRequiredFields
        }

        return PairingPayloadV1(
            version: version,
            relayUrl: relay,
            pairingSessionId: sessionId,
            pairingToken: token,
            expiresUtc: Date(timeIntervalSince1970: expUnix),
            sourceDeviceId: deviceId,
            sourceDeviceName: map["dname"] ?? "Windows PC",
            manualCode: map["code"]
        )
    }
}
