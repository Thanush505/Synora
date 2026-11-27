# Synora — Integration Test Matrix (P4.5–P4.7)

## 1. Automated & Live Verification Summary
- **`Synora.Tests` (Windows xUnit):** **98 / 98 Passed** (`0` failed, `0` skipped)
- **`Synora.Relay.Tests` (Relay xUnit):** **22 / 22 Passed** (`0` failed, `0` skipped)
- **Live Out-of-Process Production HTTPS E2E Suite:** **10 / 10 Checks Passed**
- **`SynoraTests` (iOS XCTest — 9 tests):** **Prepared & Statically Audited** (`Blocked` on Windows 11 — requires macOS + Xcode)

---

## 2. Detailed Scenario Matrix

| ID | Milestone | Scenario | Method | Result |
|---|---|---|---|---|
| **T-01** | P4.5 | Production Relay rejects plaintext HTTP (`HTTP 426`) | Automated + Live Out-of-Process | **Verified (`426`)** |
| **T-02** | P4.5 | Production Relay accepts loopback `X-Forwarded-Proto: https` | Automated + Live Out-of-Process | **Verified (`200 OK`)** |
| **T-03** | P4.5 | Direct CA-verified TLS 1.2/1.3 `/health` reports `apnsConfigured: true` | Live Out-of-Process (`curl --cacert`) | **Verified (`200 OK`)** |
| **T-04** | P4.5 | Relay process restart preserves devices, pairings & state | Live Out-of-Process Restart | **Verified (`isPaired: true`)** |
| **T-05** | P4.5 | Corrupt `relay-state.json` backed up to `.corrupt` & audit bounded | Automated (`Synora.Relay.Tests`) | **Verified** |
| **T-06** | P4.5 | Public DNS & Let's Encrypt TLS on external internet | Infrastructure Gate | **Blocked (No User Domain/VPS)** |
| **T-07** | P4.6 | Windows device registration + DPAPI token persistence | Automated + Live Out-of-Process | **Verified (`201 Created`)** |
| **T-08** | P4.6 | QR pairing initiation, `QRCoder` PNG & single-use completion | Automated + Live Out-of-Process | **Verified (`200 OK`)** |
| **T-09** | P4.6 | Single-use pairing token replay rejected | Automated + Live Out-of-Process | **Verified (`409 Conflict`)** |
| **T-10** | P4.6 | Manual 8-char code pairing (case-insensitive, SHA-256 hashed) | Automated + Live Out-of-Process | **Verified (`200 OK`)** |
| **T-11** | P4.6 | Pairing expiry (TTL), cancellation & brute-force lockout + `429` rate limit | Automated (`Synora.Relay.Tests`) | **Verified** |
| **T-12** | P4.6 | Re-pairing revokes displaced previous iOS peer (`SEC-P4-01`) | Automated (`Synora.Relay.Tests`) | **Verified (`401`)** |
| **T-13** | P4.6 | Windows detects revoked/unpaired iOS peer via `/api/v1/devices/paired` | Automated (`Synora.Tests`) | **Verified** |
| **T-14** | P4.7 | Windows normalization, Phone Link exclusion, live-only & per-app filter | Automated (`Synora.Tests`) | **Verified** |
| **T-15** | P4.7 | Relay-only Windows forwarding deduplicates & releases on failure (`REL-P4-02`) | Automated (`Synora.Tests`) | **Verified** |
| **T-16** | P4.7 | Transient APNs `503` releases Relay dedup so retry succeeds (`REL-P4-01`) | Automated (`Synora.Relay.Tests`) | **Verified (`502` -> `202` -> `200`)** |
| **T-17** | P4.7 | Oversized UTF-8 / emoji truncation (`<= 3584B` Relay, `<= 4096B` APNs) | Automated (`Synora.Tests` + `Relay.Tests`) | **Verified** |
| **T-18** | P4.7 | Live HTTPS notification ingest -> ES256 JWT + APNs wire envelope | Live Out-of-Process (`411B` payload) | **Verified (`202 AcceptedByApns`)** |
| **T-19** | P4.7 | Unpair -> `401` on iOS + `409` on Windows -> Manual re-pair recovery | Live Out-of-Process | **Verified (`202 AcceptedByApns`)** |
| **T-20** | P4.7 | Live Apple `api.push.apple.com` push & physical iPhone banner/tap/Inbox | Hardware/Credential Gate | **Blocked (Needs Mac + iPhone + `.p8`)** |
