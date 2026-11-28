# Synora — Beta Feedback & Issue Management Process (Phase 5)

## 1. How Beta Testers Report Issues
- Testers submit issues using the template in Section 4 (to the project's private beta channel or repository issue tracker once opened by the owner).
- **Privacy Rule:** Never paste Bearer tokens, pairing codes, `.p8` keys, `.env` files, or sensitive notification titles/bodies into bug reports.

## 2. Required Privacy-Safe Diagnostics
- **Windows:** App version (`0.2.0.0`), Windows 11 build, Relay `/health` JSON output (`apnsConfigured`, `apnsEnvironment`), Capture/Delivery status badge text, and redacted excerpts from `%LOCALAPPDATA%\Packages\Synora.Desktop_evxhchxrf2c1g\LocalState\logs\` (which already omit titles/bodies/tokens).
- **Relay:** `sudo journalctl -u synora-relay -n 100` (metadata-only logs) and `GET /health` response.
- **iOS:** iOS version, build type (`Debug/Sandbox` vs `Release/TestFlight`), `HomeView` status fields (`Pairing Status`, `Relay Status`, `Notifications`, `APNs & Background Boundary`).

## 3. Severity, Triage & Promotion Rules
- **P0 (Critical / Blocker):** Credential/secret exposure, crash on launch, broken HTTPS enforcement, or total delivery outage → blocks promotion; fix & re-run full regression before next RC.
- **P1 (High):** Pairing failure, missed live notification without retry/error badge, revocation failure → must fix in Phase 6 beta iteration before stable `v0.2.0` promotion.
- **P2 (Medium / UX):** Confusing error text, layout clipping, non-blocking edge case → batch into Phase 6 `v0.2.x` polish.
- Every fix requires adding/updating a unit/integration test and passing `Synora.Tests`, `Synora.Relay.Tests`, `SynoraTests` (on macOS), and secret scan (`0` hits) before promoting an RC.

---

## 4. Beta Issue Report Template

```markdown
### Summary
<!-- Concise description of the issue -->

### Severity
- [ ] P0 (Blocker)  [ ] P1 (High)  [ ] P2 (Medium)  [ ] Feedback / UX

### Environment
- Windows Version / Synora MSIX Version: (e.g., Windows 11 26200 / 0.2.0.0)
- Relay Version & Provider: (e.g., 0.2.0 / APNs [sandbox|production])
- iOS Version & Build Type: (e.g., iOS 17.5 / Debug or TestFlight)

### Steps to Reproduce
1. ...
2. ...

### Expected vs Actual Behavior
- **Expected:**
- **Actual:**

### Privacy-Safe Logs / Health Output (NO tokens, NO .p8 keys, NO private notification text)
```json
// Paste GET /health or redacted log lines here
```
```
