import Foundation

public struct RelayHealthResponse: Codable, Equatable, Sendable {
    public let status: String
    public let service: String
    public let protocolVersion: String
    public let downstreamProvider: String
    public let apnsConfigured: Bool
    public let apnsEnvironment: String?
}

public struct PairedDeviceSummaryDTO: Codable, Equatable, Sendable {
    public let isPaired: Bool
    public let pairedDeviceId: String?
    public let pairedDeviceName: String?
    public let pairedDeviceStatus: String?
    public let pairedDeviceCreatedUtc: Date?
    public let pairedDeviceLastActivityUtc: Date?
}

public struct CompletePairingResponseDTO: Codable, Equatable, Sendable {
    public let pairingSessionId: String
    public let iosDeviceId: String
    public let iosDeviceName: String
    public let pairedWindowsDeviceId: String
    public let pairedWindowsDeviceName: String
    public let accessToken: String
    public let scope: String
}

public enum RelayAPIError: Error, LocalizedError, Equatable {
    case invalidBaseUrl
    case insecureRelayUrl
    case invalidResponse
    case unauthorized
    case notFound(String)
    case conflict(String)
    case rateLimited
    case httpError(Int)
    case networkFailure

    public var errorDescription: String? {
        switch self {
        case .invalidBaseUrl:
            return "Invalid relay server URL."
        case .insecureRelayUrl:
            return "Relay URL must use HTTPS."
        case .invalidResponse:
            return "Relay returned an invalid response."
        case .unauthorized:
            return "Authentication failed or pairing token was rejected."
        case .notFound(let message):
            return message
        case .conflict(let message):
            return message
        case .rateLimited:
            return "Too many requests. Please wait a moment and try again."
        case .httpError(let code):
            return "Relay returned HTTP \(code)."
        case .networkFailure:
            return "Could not reach the Synora relay server."
        }
    }
}

public final class RelayAPIClient: Sendable {
    private let session: URLSession
    private let redirectBlocker = RedirectBlockingDelegate()
    private let allowLoopbackHttpForLocalDev: Bool

    public init(
        timeoutSeconds: TimeInterval = 10,
        allowLoopbackHttpForLocalDev: Bool = false
    ) {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = timeoutSeconds
        config.timeoutIntervalForResource = timeoutSeconds
        self.allowLoopbackHttpForLocalDev = allowLoopbackHttpForLocalDev
        self.session = URLSession(configuration: config, delegate: redirectBlocker, delegateQueue: nil)
    }

    private final class RedirectBlockingDelegate: NSObject, URLSessionTaskDelegate, Sendable {
        func urlSession(
            _ session: URLSession,
            task: URLSessionTask,
            willPerformHTTPRedirection response: HTTPURLResponse,
            newRequest request: URLRequest,
            completionHandler: @escaping (URLRequest?) -> Void
        ) {
            // Block HTTP redirects so Bearer tokens are never forwarded to an untrusted host.
            completionHandler(nil)
        }
    }

    public func checkHealth(relayBaseUrl: String) async throws -> RelayHealthResponse {
        let endpoint = try buildUrl(base: relayBaseUrl, path: "/health")
        let (data, response) = try await perform(URLRequest(url: endpoint))
        try validateStatus(response, data: data)
        return try JSONDecoder().decode(RelayHealthResponse.self, from: data)
    }

    public func completePairing(
        payload: PairingPayloadV1,
        iosDeviceName: String,
        apnsDeviceToken: String? = nil
    ) async throws -> CompletePairingResponseDTO {
        let endpoint = try buildUrl(base: payload.relayUrl, path: "/api/v1/pairing/complete")
        var request = URLRequest(url: endpoint)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")

        let body = CompletePairingRequestDTO(
            pairingSessionId: payload.pairingSessionId,
            pairingToken: payload.pairingToken,
            manualCode: nil,
            iosDeviceName: iosDeviceName,
            apnsDeviceToken: apnsDeviceToken
        )
        request.httpBody = try JSONEncoder().encode(body)

        let (data, response) = try await perform(request)
        try validateStatus(response, data: data)
        return try JSONDecoder().decode(CompletePairingResponseDTO.self, from: data)
    }

    public func completePairingWithManualCode(
        relayBaseUrl: String,
        manualCode: String,
        iosDeviceName: String,
        apnsDeviceToken: String? = nil
    ) async throws -> CompletePairingResponseDTO {
        let endpoint = try buildUrl(base: relayBaseUrl, path: "/api/v1/pairing/complete")
        var request = URLRequest(url: endpoint)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")

        let body = CompletePairingRequestDTO(
            pairingSessionId: nil,
            pairingToken: nil,
            manualCode: manualCode.trimmingCharacters(in: .whitespacesAndNewlines).uppercased(),
            iosDeviceName: iosDeviceName,
            apnsDeviceToken: apnsDeviceToken
        )
        request.httpBody = try JSONEncoder().encode(body)

        let (data, response) = try await perform(request)
        try validateStatus(response, data: data)
        return try JSONDecoder().decode(CompletePairingResponseDTO.self, from: data)
    }

    public func fetchPairedDeviceSummary(credentials: PairedDeviceCredentials) async throws -> PairedDeviceSummaryDTO {
        let endpoint = try buildUrl(base: credentials.relayUrl, path: "/api/v1/devices/paired")
        var request = URLRequest(url: endpoint)
        request.httpMethod = "GET"
        request.setValue("Bearer \(credentials.accessToken)", forHTTPHeaderField: "Authorization")

        let (data, response) = try await perform(request)
        try validateStatus(response, data: data)
        let decoder = SynoraISO8601.makeJSONDecoder()
        return try decoder.decode(PairedDeviceSummaryDTO.self, from: data)
    }

    public func revokeDevice(credentials: PairedDeviceCredentials) async throws {
        let endpoint = try buildUrl(
            base: credentials.relayUrl,
            path: "/api/v1/devices/\(credentials.iosDeviceId)/revoke"
        )
        var request = URLRequest(url: endpoint)
        request.httpMethod = "POST"
        request.setValue("Bearer \(credentials.accessToken)", forHTTPHeaderField: "Authorization")

        let (data, response) = try await perform(request)
        try validateStatus(response, data: data)
    }

    public func updateApnsToken(credentials: PairedDeviceCredentials, apnsDeviceToken: String) async throws {
        let endpoint = try buildUrl(
            base: credentials.relayUrl,
            path: "/api/v1/devices/\(credentials.iosDeviceId)/apns-token"
        )
        var request = URLRequest(url: endpoint)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("Bearer \(credentials.accessToken)", forHTTPHeaderField: "Authorization")
        request.httpBody = try JSONEncoder().encode(["apnsDeviceToken": apnsDeviceToken])

        let (data, response) = try await perform(request)
        try validateStatus(response, data: data)
    }

    public func validateRelayEndpointUrl(base: String, path: String = "/health") throws -> URL {
        try buildUrl(base: base, path: path)
    }

    private func perform(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        do {
            let (data, response) = try await session.data(for: request)
            guard let http = response as? HTTPURLResponse else {
                throw RelayAPIError.invalidResponse
            }
            return (data, http)
        } catch let error as RelayAPIError {
            throw error
        } catch {
            throw RelayAPIError.networkFailure
        }
    }

    private func validateStatus(_ response: HTTPURLResponse, data: Data) throws {
        switch response.statusCode {
        case 200...299:
            return
        case 401, 403:
            throw RelayAPIError.unauthorized
        case 404:
            let detail = decodeServerErrorMessage(from: data) ?? "Pairing session or device was not found."
            throw RelayAPIError.notFound(detail)
        case 409:
            let detail = decodeServerErrorMessage(from: data) ?? "Pairing session is no longer active or already completed."
            throw RelayAPIError.conflict(detail)
        case 426:
            throw RelayAPIError.insecureRelayUrl
        case 429:
            throw RelayAPIError.rateLimited
        default:
            throw RelayAPIError.httpError(response.statusCode)
        }
    }

    private func decodeServerErrorMessage(from data: Data) -> String? {
        guard !data.isEmpty,
              let decoded = try? JSONDecoder().decode(ServerErrorDTO.self, from: data),
              let message = decoded.error?.trimmingCharacters(in: .whitespacesAndNewlines),
              !message.isEmpty else {
            return nil
        }
        return message
    }

    private func buildUrl(base: String, path: String) throws -> URL {
        let trimmed = base
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        guard !trimmed.isEmpty,
              let baseComponents = URLComponents(string: trimmed),
              let scheme = baseComponents.scheme?.lowercased(),
              let host = baseComponents.host,
              !host.isEmpty else {
            throw RelayAPIError.invalidBaseUrl
        }

        let isHttps = scheme == "https"
        let isLoopbackHttp = allowLoopbackHttpForLocalDev
            && scheme == "http"
            && (host == "127.0.0.1" || host == "localhost" || host == "::1")

        guard isHttps || isLoopbackHttp else {
            if scheme == "http" {
                throw RelayAPIError.insecureRelayUrl
            }
            throw RelayAPIError.invalidBaseUrl
        }

        guard let url = URL(string: trimmed + path) else {
            throw RelayAPIError.invalidBaseUrl
        }
        return url
    }

    private struct ServerErrorDTO: Decodable {
        let error: String?
    }

    internal struct CompletePairingRequestDTO: Encodable, Equatable {
        let pairingSessionId: String?
        let pairingToken: String?
        let manualCode: String?
        let iosDeviceName: String
        let apnsDeviceToken: String?
    }
}
