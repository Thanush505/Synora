# Synora — Phase 5 External Validation Results

## 1. Honest Validation Summary
No external cloud VPS, macOS/Xcode build, Apple Developer `.p8` APNs push, or physical iPhone runtime execution occurred in Phase 5 because those external prerequisites are absent on this Windows 11 host.

## 2. Detailed Validation Classification

| Validation Area | Classification | Notes |
|---|---|---|
| **Windows Unit & Integration Tests (`Synora.Tests`)** | **Automated test verified** | Executed in Phase 5 (`98/98` passed, `0` failed, `0` skipped). |
| **Windows `Release\|x64` Build & MSIX (`0.2.0.0`)** | **Build verified** + **Actually executed** | `Release\|x64` built (`0` warnings/errors); `Synora.Desktop_0.2.0.0_x64__evxhchxrf2c1g` installed (`Ok`); `SHA256` verified. |
| **Relay Unit & Integration Tests (`Synora.Relay.Tests`)** | **Automated test verified** | Executed in Phase 5 (`22/22` passed, `0` failed, `0` skipped). |
| **Relay `Release` Build & Bundle Checksum** | **Build verified** + **Actually executed** | `Synora.Relay` `Release` built (`0` warnings/errors); `Synora.Relay_0.2.0_deploy_bundle.zip` `SHA256` verified. |
| **Local Production-Mode HTTPS & Wire APNs (Prior P4.5–P4.8)** | **Log verified** *(Local Only)* | Verified locally in P4.5–P4.8 (`HTTP 426`, `X-Forwarded-Proto: https`, `--healthcheck`, restart persistence, `/3/device/<token>` wire stub). **Not** public VPS or live Apple APNs. |
| **Public VPS Deployment, DNS & Let's Encrypt TLS** | **Blocked / Not tested** | Awaits user Linux VPS + domain (`.\scripts\verify-public-relay.ps1`). |
| **macOS Xcode Generation, Build, `XCTest` & Simulator** | **Blocked / Not tested** | Awaits macOS + Xcode (`./scripts/macos-bringup-verify.sh`). |
| **Live Apple APNs (`api.sandbox.push.apple.com` / `api.push.apple.com`)** | **Blocked / Not tested** | Awaits Apple `.p8` key, `TeamId`, `KeyId`, and physical iPhone device token. |
| **Physical iPhone Pairing, Foreground/Background/Cold-Launch Tap & Inbox** | **Blocked / Not tested** | Awaits signed iOS build on physical iPhone + public HTTPS Relay. |
