import Foundation

/// Shared ISO-8601 date parser/encoder compatible with both standard RFC 3339 strings
/// (`2026-11-28T01:00:00Z`) and .NET `DateTimeOffset` fractional-second strings
/// (`2026-11-28T01:00:00.1234567+00:00`).
public enum SynoraISO8601 {
    public static func parse(_ string: String) -> Date? {
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = fractional.date(from: string) {
            return date
        }

        let standard = ISO8601DateFormatter()
        standard.formatOptions = [.withInternetDateTime]
        return standard.date(from: string)
    }

    public static func format(_ date: Date) -> String {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.string(from: date)
    }

    public static func makeJSONDecoder() -> JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let container = try decoder.singleValueContainer()
            let raw = try container.decode(String.self)
            if let parsed = parse(raw) {
                return parsed
            }
            throw DecodingError.dataCorruptedError(
                in: container,
                debugDescription: "Invalid ISO-8601 timestamp '\(raw)'."
            )
        }
        return decoder
    }

    public static func makeJSONEncoder() -> JSONEncoder {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .custom { date, encoder in
            var container = encoder.singleValueContainer()
            try container.encode(format(date))
        }
        return encoder
    }
}

/// Versioned Synora Notification Protocol v1 matching Windows Synora and Synora.Relay.
public struct NotificationProtocolMessageV1: Codable, Equatable, Identifiable, Sendable {
    public let protocolVersion: String
    public let messageId: String
    public let notificationId: String
    public let source: SourceInfo
    public let content: ContentInfo
    public let timestamps: TimestampsInfo
    public let delivery: DeliveryInfo

    public var id: String { messageId }

    public var isExpired: Bool {
        Date() >= timestamps.expiresUtc
    }

    public struct SourceInfo: Codable, Equatable, Sendable {
        public let appId: String?
        public let displayName: String
    }

    public struct ContentInfo: Codable, Equatable, Sendable {
        public let title: String?
        public let body: String?
    }

    public struct TimestampsInfo: Codable, Equatable, Sendable {
        public let createdUtc: Date
        public let capturedUtc: Date
        public let expiresUtc: Date
    }

    public struct DeliveryInfo: Codable, Equatable, Sendable {
        public let origin: String
        public let sourceDeviceId: String
    }

    public static func decodeValidated(from data: Data) throws -> NotificationProtocolMessageV1 {
        let decoder = SynoraISO8601.makeJSONDecoder()
        let decoded = try decoder.decode(NotificationProtocolMessageV1.self, from: data)
        guard decoded.protocolVersion == "1" else {
            throw ProtocolValidationError.unsupportedVersion(decoded.protocolVersion)
        }
        guard !decoded.messageId.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              !decoded.notificationId.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            throw ProtocolValidationError.missingRequiredFields
        }
        return decoded
    }
}

public enum ProtocolValidationError: Error, Equatable {
    case unsupportedVersion(String)
    case missingRequiredFields
}
