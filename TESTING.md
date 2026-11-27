# Synora Automated Testing Guide

## Overview

Synora includes a permanent xUnit automated test suite in **`Synora.Tests`** (`Synora.Tests\Synora.Tests.csproj`), integrated directly into `Synora.sln`.

- **Test framework:** xUnit (`2.9.3`) with `Microsoft.NET.Test.Sdk` (`17.13.0`) and `xunit.runner.visualstudio` (`2.8.2`)
- **Target framework:** `net10.0-windows10.0.26100.0` (`x64`)
- **Architecture:** `Synora.Tests` compiles Synora's XAML-independent layers (`Configuration`, `Logging`, `Models`, `Services`, `ViewModels`) directly so tests run in standard unpackaged `testhost.exe` via `dotnet test` without triggering Windows App SDK's MSIX `WinExe` `[ModuleInitializer]` (`DeploymentManager.Initialize`), and without requiring MSIX installation, Windows notification permissions, live toast notifications, or a live ntfy server.

---

## Test Organization

- `Synora.Tests\Filtering\NotificationFilteringServiceTests.cs` — `AllApplications`, `Allowlist`, and `Blocklist` modes, per-app allow/block/reset rules, runtime updates, app discovery, AUMID/display-name fallback, unknown identity handling, and Phone Link exclusion.
- `Synora.Tests\Forwarding\ForwardingPolicyAndDeliveryTests.cs` — Live-only forwarding enforcement, Phone Link exclusion, pre-delivery filter rejection, fail-closed filter error handling, deduplication, and mocked HTTP tests for `NtfyDeliveryService` (Bearer header & redirect protection).
- `Synora.Tests\Forwarding\NtfyRetryResilienceTests.cs` — Bounded retry policy (`NtfyRetryPolicy`), retryable vs. permanent HTTP/network failure classification, exponential backoff sequencing, `Retry-After` delta/date parsing and upper-bound clamping, cancellation during backoff/before attempts, and retry log privacy.
- `Synora.Tests\Forwarding\CoordinatorRetryLifecycleTests.cs` — End-to-end `NotificationForwardingCoordinator` reservation/release semantics across retries, duplicate retry-chain prevention, cancellation recovery, and baseline status restoration.
- `Synora.Tests\Tray\TrayStatusAndDiagnosticsTests.cs` — Centralized `TrayStatusCoordinator` and `TrayOperationalStatus` state transitions, concurrent in-flight delivery aggregation, Win32 127-character tooltip bounds, update deduplication, disposal safety, and tooltip/menu privacy guarantees.
- `Synora.Tests\Processing\NotificationProcessorTests.cs` — Centralized notification text/timestamp normalization, fallback hash IDs, and source exclusion.
- `Synora.Tests\Persistence\SettingsPersistenceTests.cs` — `LaunchBehaviorSettingsStore`, `NotificationFilterSettingsStore`, and `NtfySettingsStore` defaults, round-trips, malformed/partial JSON recovery, duplicate app merging, and cross-file isolation.
- `Synora.Tests\Launch\LaunchBehaviorAndStartupTests.cs` — `LaunchBehaviorPolicy` (minimized-to-tray + safe fallback when tray init fails, auto-start capture + duplicate start prevention) and `WindowsStartupService.MapState`.
- `Synora.Tests\Security\CredentialStoreBoundaryTests.cs` — Portable unit tests using an isolated fake `ITokenDataProtector` plus a `[Trait("Category", "WindowsDpapi")]` Windows DPAPI round-trip test using synthetic dummy tokens.

---

## Running Tests from the Terminal

> **Note for user-local .NET 10 SDK installations:** If `dotnet` is installed under `%LOCALAPPDATA%\Microsoft\dotnet` and not on the global `PATH`, prepend it in PowerShell first:
> ```powershell
> $env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet"
> $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
> ```

### Run the entire test suite
```powershell
dotnet test "C:\Users\Thanu\OneDrive\Desktop\Synora\Synora.sln" -p:Platform=x64 -v minimal
```

### Repeatability run (without rebuilding)
```powershell
dotnet test "C:\Users\Thanu\OneDrive\Desktop\Synora\Synora.sln" -p:Platform=x64 --no-build -v minimal
```

### Run the Windows DPAPI integration test separately
```powershell
dotnet test "C:\Users\Thanu\OneDrive\Desktop\Synora\Synora.Tests\Synora.Tests.csproj" -p:Platform=x64 --filter "Category=WindowsDpapi"
```

### Exclude Windows DPAPI integration tests (portable unit tests only)
```powershell
dotnet test "C:\Users\Thanu\OneDrive\Desktop\Synora\Synora.Tests\Synora.Tests.csproj" -p:Platform=x64 --filter "Category!=WindowsDpapi"
```

---

## Outbound Retry, Deduplication & Tray Status Behavior

- **Retry policy (`NtfyRetryPolicy`):** Maximum **3 total attempts** (1 immediate attempt + up to 2 retries at `1s` then `2s` exponential backoff, capped at `15s`). Honors HTTP `Retry-After` (delta-seconds or HTTP-date) when positive, clamped to `15s`.
- **Retryable failures:** Transient network `HttpRequestException`s, request timeouts (`TaskCanceledException` when not caller-canceled), and HTTP `408`, `429`, `500`, `502`, `503`, `504` (plus transient `5xx` excluding `501`/`505`).
- **Permanent failures (never retried):** HTTP `3xx` redirects, `400`, `401`, `403`, `404` (and other `4xx`), TLS `AuthenticationException`, and configuration/credential validation errors.
- **Cancellation & deduplication:** Each notification acquires a single `ForwardingPolicy` reservation before entering the retry loop, preventing duplicate retry chains. On success, the reservation stays finalized; on retry exhaustion, permanent failure, or cancellation/shutdown, `ReleaseOnFailure` releases the reservation so notifications are never permanently stuck, and cancellation aborts promptly without incrementing failure counters.
- **System tray diagnostics (`TrayStatusCoordinator` & `SystemTrayService`):** Event-driven status reflects capture (`Stopped`, `Starting`, `Active`, `Needs Permission`, `Unavailable`), forwarding (`Disabled`, `Needs Config`, `Enabled`), and aggregate concurrent delivery state (`Delivering`, `Retrying`, `Failed`). Tooltips are strictly `<= 127` characters, deduplicated, and constructed solely from enums so notification content, topics, URLs, and Bearer tokens can never appear in tray tooltips or menu items.

---

## Isolation, Limitations & Packaged Verification

- **Isolation:** Every test uses `TestTempWorkspace` (`%TEMP%\SynoraTests\<guid>`), isolated `AppLogger` files, synthetic dummy data, and mocked `HttpMessageHandler`s — never touching real user configuration, DPAPI files, or live servers.
- **Unit test limitations:** Building and running `Synora.Tests` requires Windows x64 (`net10.0-windows10.0.26100.0`). Headless unit tests do not exercise live WinRT `UserNotificationListener` permission/toast events, MSIX `StartupTask` OS registration, interactive Win32 taskbar `Shell_NotifyIconW` rendering/clicks, or WinUI 3 XAML UI rendering; those require packaged MSIX runtime verification.
