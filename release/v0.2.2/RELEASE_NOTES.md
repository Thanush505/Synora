# Synora v0.2.2

## Highlights

- **GitHub-Based Auto-Update System**: Check for updates manually or automatically on launch, view available version details and release notes, download updates with progress reporting, and launch Windows App Installer updates directly from **Settings → Updates**.
- **Update Preferences & Persistence**: Configure automatic update checks, optional automatic installation, update check intervals, and prerelease opt-in—persisted safely alongside existing Synora `LocalState` settings.
- **Package Integrity & Security Verification**: Enforces HTTPS GitHub release URLs, verifies downloaded MSIX files against `SHA256SUMS.txt`, and inspects Authenticode signature trust before launching installation.
- **Windows App Installer & CI/CD Workflows**: Added `installer/Synora.appinstaller`, `scripts/Generate-AppInstaller.ps1`, `.github/workflows/ci.yml`, `.github/workflows/release.yml`, and `docs/AUTO_UPDATE_GUIDE.md`.

## Assets

- `Synora_0.2.2.0_x64.msix` — Windows 11 self-contained `x64` MSIX package (`66,356,307` bytes)
- `Synora.appinstaller` — Windows App Installer manifest targeting `v0.2.2`
- `SHA256SUMS.txt` — SHA-256 verification checksums

> **Signing note:** `Synora_0.2.2.0_x64.msix` is currently built unsigned (`AppxPackageSigningEnabled=False`) until `MSIX_SIGNING_CERT_BASE64` and `MSIX_SIGNING_CERT_PASSWORD` are configured in GitHub Actions Secrets for signed releases.

## SHA-256 Checksums

```text
b5820eb1c75fec5f6c07cc32dadf5f422d1b750d163a3bfdac884cccb5dd9a61  Synora_0.2.2.0_x64.msix
ddab81eb423367b36ee191f6a8269de2b9a426c1cfaa1fa1ddfbb394b5368c14  Synora.appinstaller
```

## Verification

- `Synora.Tests`: **119 / 119 passed** (`Release|x64`)
- `Synora` MSIX build (`Release|x64`): **0 warnings, 0 errors**
- In-place local update verified (`0.2.1.0` → `0.2.2.0`) with all `LocalState` settings preserved.
