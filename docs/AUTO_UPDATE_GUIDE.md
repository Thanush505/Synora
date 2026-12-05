# Synora GitHub Auto-Update System Guide

Synora uses **GitHub Releases**, **GitHub Actions**, and **Windows MSIX App Installer** to deliver secure, in-place Windows 11 updates directly from **Settings → Application Updates** without losing user configuration (`LocalState`, `ntfy` settings, DPAPI credentials, or application filtering rules).

---

## 1. Architecture Overview

1. **CI Workflow (`.github/workflows/ci.yml`):** Runs on every push and pull request to `main` (`windows-latest`), restoring `.NET 10`, running `Synora.Tests`, and verifying the `Release|x64` build.
2. **Release Workflow (`.github/workflows/release.yml`):** Triggered by pushing a semantic version tag (`vX.Y.Z`, e.g., `v0.2.2`). It validates tag/manifest version consistency, runs all automated tests, builds `Synora_X.Y.Z.0_x64.msix`, signs it with your certificate from GitHub Actions Secrets, verifies the Authenticode signature + publisher identity (`CN=SynoraDev`), generates `SHA256SUMS.txt` and `Synora.appinstaller`, and publishes all assets to GitHub Releases.
3. **App Installer Manifest (`installer/Synora.appinstaller`):** Points to the stable evergreen URL `https://github.com/Thanush505/Synora/releases/latest/download/Synora.appinstaller` so installed copies always resolve the latest signed release.
4. **In-App Update Manager (`Settings → Application Updates`):** Queries GitHub Releases over HTTPS, compares 4-part versions, verifies SHA-256 + `AppxManifest.xml` identity/publisher/architecture + Windows Authenticode signature, and hands verified packages to **Windows App Installer** for safe in-place upgrades.

---

## 2. Signing Certificate & GitHub Secrets Setup

> **Critical:** Windows App Installer requires every production MSIX package to be digitally signed with a certificate whose `Subject` matches `Package.appxmanifest` (`Publisher="CN=SynoraDev"`). Never commit `.pfx` files or passwords to Git.

### Option A — Publicly Trusted Code Signing Certificate (Recommended for Public Distribution)
- Obtain a Code Signing certificate (or Microsoft Trusted Signing) matching your publisher identity, update `Package.appxmanifest` `Publisher` if migrating to a new organizational CA identity, and export the `.pfx` (or configure Trusted Signing in `release.yml`).

### Option B — Self-Signed Certificate Matching Existing `CN=SynoraDev` Identity (Personal / Beta)
1. Generate a reusable `CN=SynoraDev` code-signing certificate in PowerShell (outside the repo):
   ```powershell
   $cert = New-SelfSignedCertificate `
     -Type Custom `
     -Subject "CN=SynoraDev" `
     -KeyUsage DigitalSignature `
     -FriendlyName "Synora Code Signing" `
     -CertStoreLocation "Cert:\CurrentUser\My" `
     -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") `
     -NotAfter (Get-Date).AddYears(3)

   $pwd = Read-Host -AsSecureString "Enter PFX password"
   Export-PfxCertificate -Cert $cert -FilePath "$HOME\synora-signing.pfx" -Password $pwd
   Export-Certificate -Cert $cert -FilePath "$HOME\synora-signing.cer"
   ```
2. **Base64-encode the PFX** for GitHub Secrets (never commit the output):
   ```powershell
   [Convert]::ToBase64String([IO.File]::ReadAllBytes("$HOME\synora-signing.pfx")) | Set-Clipboard
   ```
3. Add two repository secrets in **GitHub → Settings → Secrets and variables → Actions**:
   - `MSIX_SIGNING_CERT_BASE64`: The Base64-encoded `.pfx` string.
   - `MSIX_SIGNING_CERT_PASSWORD`: The `.pfx` export password.
4. On any Windows machine installing self-signed builds, import `synora-signing.cer` once into **Local Machine → Trusted People** (or **Trusted Root Certification Authorities**).
   - *Migrating an existing Developer Mode (`Add-AppxPackage -Register`) install to signed App Installer:* Back up `%LOCALAPPDATA%\Packages\Synora.Desktop_evxhchxrf2c1g\LocalState`, run `Get-AppxPackage Synora.Desktop | Remove-AppxPackage -PreserveApplicationData`, and install the signed `Synora.appinstaller` / `.msix`. All subsequent signed releases update in-place automatically.

---

## 3. How to Bump Version & Publish a Release

1. Update the version consistently in all 3 files (for example, `0.2.2` / `0.2.2.0`):
   - `Synora/Synora.csproj` → `<Version>0.2.2</Version>`
   - `Synora/Package.appxmanifest` → `Version="0.2.2.0"`
   - `Synora/Configuration/AppMetadata.cs` → `ReleaseVersion = "0.2.2"`
2. Update `installer/Synora.appinstaller` (or run `./scripts/Generate-AppInstaller.ps1 -Version 0.2.2.0 -ReleaseTag v0.2.2`).
3. Create `release/v0.2.2/RELEASE_NOTES.md` using the standard headings (*Version*, *Release date*, *New features*, *Improvements*, *Bug fixes*, *Security fixes*, *Known issues*).
4. Commit to `main`, create and push the tag:
   ```powershell
   git tag -a v0.2.2 -m "Synora v0.2.2"
   git push origin main
   git push origin v0.2.2
   ```
5. `.github/workflows/release.yml` automatically validates, tests, builds, signs, verifies, and publishes `Synora_0.2.2.0_x64.msix`, `Synora.appinstaller`, `SHA256SUMS.txt`, and `release-notes.md`.

---

## 4. User Update Flow

- Open **Synora → Settings → Application Updates**.
- **Recommended defaults:** Automatic checking **ON**, automatic downloading **ON**, automatic installation **OFF**.
- Click **Check for Updates** anytime, review formatted **Release Notes**, and click **Download Update** / **Install Update** (or **Remind Me Later**).
- When **Install Update** is clicked, Synora hands the verified `.msix` to **Windows App Installer**, preserving all `LocalState` settings (`ntfy-settings.json`, DPAPI tokens, `filter-settings.json`, `launch-settings.json`, and `update-settings.json`).

---

## 5. Troubleshooting & Recovering from a Failed Release

- **"Update package is not digitally signed" / `0x800B0109` untrusted root:** Ensure `release.yml` signed the MSIX with your configured certificate and, for self-signed beta certs, that the public `.cer` is trusted in `LocalMachine\TrustedPeople`.
- **GitHub API rate limit (`HTTP 403`/`429`):** Wait until the hourly unauthenticated GitHub API window resets and click **Check for Updates** again.
- **Recovering from a bad release:** Mark the faulty GitHub Release as a Draft or delete it (so `releases/latest` immediately reverts to the previous good release), fix the issue on `main`, bump to the next patch version (never overwrite published version numbers), and tag the new release.
