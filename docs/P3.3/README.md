# Synora P3.3 — Relay Backend Foundation

- **Stack:** ASP.NET Core on `.NET 10` (`relay\src\Synora.Relay`).
- **Endpoints:** `GET /health`, `POST /api/v1/devices/register`, `POST /api/v1/pairing/initiate`, `POST /api/v1/pairing/complete`, `GET /api/v1/pairing/{id}/status`, `POST /api/v1/devices/{id}/revoke`, `POST /api/v1/devices/{id}/rotate-token`, `POST /api/v1/notifications`.
- **Security:** SHA-256 hashed Bearer tokens, `CryptographicOperations.FixedTimeEquals`, scoped permissions (`windows:publish`, `ios:read`), single-use pairing tokens with 5-minute TTL and 5-attempt lockout, fixed-window rate limiting (`429 Too Many Requests`), zero notification body persistence or secret logging.
- **Downstream Delivery:** `IDownstreamDeliveryProvider` with `MockDownstreamDeliveryProvider` for local/test validation and `ApnsOptions` configuration boundary for future APNs `.p8` HTTP/2 integration.
- **Tests:** 5 integration tests in `relay\tests\Synora.Relay.Tests\RelayEndpointsAndSecurityTests.cs` using `WebApplicationFactory<Program>` + live loopback `/health` check (`HTTP 200`).
