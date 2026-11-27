# Synora Relay Backend (`Synora.Relay`)

Development foundation for the Synora Windows-to-iPhone relay service (ASP.NET Core on `.NET 10`).

## Implemented Capabilities (P3.3)
- **Health:** `GET /health`
- **Device Registration & Lifecycle:** `POST /api/v1/devices/register`, `POST /api/v1/devices/{deviceId}/revoke`, `POST /api/v1/devices/{deviceId}/rotate-token`
- **Single-Use Pairing:** `POST /api/v1/pairing/initiate`, `POST /api/v1/pairing/complete`, `GET /api/v1/pairing/{pairingSessionId}/status`
- **Protocol v1 Ingestion:** `POST /api/v1/notifications` (Bearer auth, `windows:publish` scope enforcement, `3,584`-byte UTF-8 limit, expiration check, `messageId` deduplication, rate limiting)
- **Downstream Delivery Abstraction:** `IDownstreamDeliveryProvider` with `MockDownstreamDeliveryProvider` for local/test execution and `ApnsOptions` boundary for future APNs `.p8` HTTP/2 integration.
- **Storage:** `JsonFileRelayStore` persisting device registrations, pairing sessions, revocations, and metadata-only deduplication records (no notification titles/bodies stored).

## Running Locally (Development Only)

```powershell
$env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
dotnet run --project relay\src\Synora.Relay\Synora.Relay.csproj --urls "http://127.0.0.1:5080"
```

> **Development Security Note:** Production deployments must sit behind HTTPS/TLS (`https://`). Local `http://127.0.0.1` is strictly for loopback development and testing.

## Running Relay Tests

```powershell
dotnet test relay\tests\Synora.Relay.Tests\Synora.Relay.Tests.csproj -v minimal
```
