using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Result of Windows Authenticode signature and certificate publisher verification.
/// </summary>
public sealed record PackageSignatureVerificationResult(
    bool IsTrusted,
    string Message,
    string? SignerSubject = null);

/// <summary>
/// Verifies the digital signature and signer certificate identity of an MSIX package.
/// </summary>
public interface IPackageSignatureVerifier
{
    PackageSignatureVerificationResult Verify(string packageFilePath, string expectedPublisher);
}

/// <summary>
/// Production Windows Authenticode verifier using WinVerifyTrust and X509Certificate2 subject inspection.
/// Rejects unsigned packages, tampered packages, untrusted certificate chains, and publisher mismatches.
/// </summary>
public sealed class WindowsAuthenticodeSignatureVerifier : IPackageSignatureVerifier
{
    private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public PackageSignatureVerificationResult Verify(string packageFilePath, string expectedPublisher)
    {
        if (string.IsNullOrWhiteSpace(packageFilePath) || !File.Exists(packageFilePath))
        {
            return new PackageSignatureVerificationResult(false, "Downloaded package file does not exist.");
        }

        string? signerSubject = null;
        try
        {
            X509Certificate2 cert = X509CertificateLoader.LoadCertificateFromFile(packageFilePath);
            using (cert)
            {
                signerSubject = cert.Subject;
            }
        }
        catch
        {
            return new PackageSignatureVerificationResult(
                false,
                "Update package is not digitally signed. Unsigned packages cannot be installed automatically.");
        }

        if (string.IsNullOrWhiteSpace(signerSubject)
            || !signerSubject.Contains(expectedPublisher, StringComparison.OrdinalIgnoreCase))
        {
            return new PackageSignatureVerificationResult(
                false,
                $"Package signer '{signerSubject ?? "Unknown"}' does not match expected publisher '{expectedPublisher}'.",
                signerSubject);
        }

        uint status = VerifyWithWinTrust(packageFilePath);
        if (status != 0)
        {
            return new PackageSignatureVerificationResult(
                false,
                $"Windows Authenticode signature verification failed (0x{status:X8}). The signing certificate may be untrusted or invalid.",
                signerSubject);
        }

        return new PackageSignatureVerificationResult(
            true,
            "Package Authenticode signature and publisher verified.",
            signerSubject);
    }

    private static uint VerifyWithWinTrust(string filePath)
    {
        var fileInfo = new WinTrustFileInfo
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            pcwszFilePath = Marshal.StringToCoTaskMemUni(filePath),
            hFile = IntPtr.Zero,
            pgKnownSubject = IntPtr.Zero
        };

        IntPtr fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            var trustData = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                pPolicyCallbackData = IntPtr.Zero,
                pSIPClientData = IntPtr.Zero,
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = 0, // WTD_REVOKE_NONE (respects offline/local trusted certs)
                dwUnionChoice = 1, // WTD_CHOICE_FILE
                pFile = fileInfoPtr,
                dwStateAction = 1, // WTD_STATEACTION_VERIFY
                hWVTStateData = IntPtr.Zero,
                pwszURLReference = IntPtr.Zero,
                dwProvFlags = 0x00000010, // WTD_REVOCATION_CHECK_NONE
                dwUIContext = 0
            };

            Guid action = WinTrustActionGenericVerifyV2;
            uint result = WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);

            // Clean up state handle.
            trustData.dwStateAction = 2; // WTD_STATEACTION_CLOSE
            _ = WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);

            return result;
        }
        finally
        {
            if (fileInfo.pcwszFilePath != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(fileInfo.pcwszFilePath);
            }

            Marshal.FreeCoTaskMem(fileInfoPtr);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WinTrustData pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
    }
}

/// <summary>
/// Performs defense-in-depth validation on downloaded MSIX update packages:
/// filename/extension, SHA-256 checksum, AppxManifest.xml identity/publisher/version/architecture,
/// and Windows Authenticode signature verification.
/// </summary>
public sealed partial class UpdatePackageVerifier
{
    public const string ExpectedPackageName = "Synora.Desktop";
    public const string ExpectedPublisher = "CN=SynoraDev";
    public const string ExpectedArchitecture = "x64";

    private readonly IPackageSignatureVerifier _signatureVerifier;

    [GeneratedRegex(@"^(?<hash>[a-fA-F0-9]{64})\s+\*?(?<file>.+)$")]
    private static partial Regex ChecksumLineRegex();

    public UpdatePackageVerifier(IPackageSignatureVerifier? signatureVerifier = null)
    {
        _signatureVerifier = signatureVerifier ?? new WindowsAuthenticodeSignatureVerifier();
    }

    public static string? ExtractExpectedSha256(string? checksumsManifestText, string targetAssetFileName)
    {
        if (string.IsNullOrWhiteSpace(checksumsManifestText) || string.IsNullOrWhiteSpace(targetAssetFileName))
        {
            return null;
        }

        string[] lines = checksumsManifestText.Replace("\r\n", "\n").Split('\n');
        foreach (string rawLine in lines)
        {
            Match match = ChecksumLineRegex().Match(rawLine.Trim());
            if (!match.Success)
            {
                continue;
            }

            string fileRef = match.Groups["file"].Value.Trim();
            string leaf = Path.GetFileName(fileRef);
            if (leaf.Equals(targetAssetFileName, StringComparison.OrdinalIgnoreCase))
            {
                return match.Groups["hash"].Value.ToLowerInvariant();
            }
        }

        return null;
    }

    public UpdatePackageValidationResult VerifyPackage(
        string packageFilePath,
        GitHubReleaseInfo expectedRelease,
        string? expectedSha256Hex = null)
    {
        ArgumentNullException.ThrowIfNull(expectedRelease);

        if (string.IsNullOrWhiteSpace(packageFilePath) || !File.Exists(packageFilePath))
        {
            return new UpdatePackageValidationResult(false, "Downloaded update package file was not found.");
        }

        string fileName = Path.GetFileName(packageFilePath);
        if (!fileName.EndsWith(".msix", StringComparison.OrdinalIgnoreCase))
        {
            return new UpdatePackageValidationResult(false, $"Rejected unexpected asset type '{fileName}'. Only .msix packages are permitted.");
        }

        string actualSha256;
        try
        {
            using FileStream fs = File.OpenRead(packageFilePath);
            actualSha256 = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }
        catch (Exception ex)
        {
            return new UpdatePackageValidationResult(false, $"Could not compute SHA-256 digest ({ex.GetType().Name}).");
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256Hex)
            && !string.Equals(actualSha256, expectedSha256Hex.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new UpdatePackageValidationResult(
                false,
                "SHA-256 checksum mismatch. The downloaded package may be corrupted or modified.",
                ActualSha256: actualSha256);
        }

        // Inspect AppxManifest.xml inside the MSIX archive to validate package identity, publisher, version, and architecture.
        string? pkgName;
        string? publisher;
        string? version;
        string? architecture;

        try
        {
            using ZipArchive archive = ZipFile.OpenRead(packageFilePath);
            ZipArchiveEntry? manifestEntry = archive.GetEntry("AppxManifest.xml");
            if (manifestEntry is null)
            {
                return new UpdatePackageValidationResult(
                    false,
                    "Invalid MSIX package: AppxManifest.xml is missing.",
                    ActualSha256: actualSha256);
            }

            using Stream manifestStream = manifestEntry.Open();
            XDocument doc = XDocument.Load(manifestStream);
            XElement? identity = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Identity");
            if (identity is null)
            {
                return new UpdatePackageValidationResult(
                    false,
                    "Invalid MSIX package: <Identity> element is missing from AppxManifest.xml.",
                    ActualSha256: actualSha256);
            }

            pkgName = identity.Attribute("Name")?.Value?.Trim();
            publisher = identity.Attribute("Publisher")?.Value?.Trim();
            version = identity.Attribute("Version")?.Value?.Trim();
            architecture = identity.Attribute("ProcessorArchitecture")?.Value?.Trim();
        }
        catch (Exception ex)
        {
            return new UpdatePackageValidationResult(
                false,
                $"Malformed MSIX package metadata ({ex.GetType().Name}).",
                ActualSha256: actualSha256);
        }

        if (!string.Equals(pkgName, ExpectedPackageName, StringComparison.Ordinal))
        {
            return new UpdatePackageValidationResult(
                false,
                $"Unexpected package identity '{pkgName}'. Expected '{ExpectedPackageName}'.",
                actualSha256, pkgName, publisher, version, architecture);
        }

        if (!string.Equals(publisher, ExpectedPublisher, StringComparison.Ordinal))
        {
            return new UpdatePackageValidationResult(
                false,
                $"Package publisher '{publisher}' does not match expected publisher '{ExpectedPublisher}'.",
                actualSha256, pkgName, publisher, version, architecture);
        }

        if (!string.Equals(architecture, ExpectedArchitecture, StringComparison.OrdinalIgnoreCase))
        {
            return new UpdatePackageValidationResult(
                false,
                $"Unsupported package architecture '{architecture}'. Only '{ExpectedArchitecture}' is supported.",
                actualSha256, pkgName, publisher, version, architecture);
        }

        string expectedFourPart = UpdateVersionComparer.FormatFourPart(expectedRelease.Version);
        if (!UpdateVersionComparer.TryParseVersion(version, out Version manifestVer)
            || UpdateVersionComparer.FormatFourPart(manifestVer) != expectedFourPart)
        {
            return new UpdatePackageValidationResult(
                false,
                $"Package manifest version '{version}' does not match release version '{expectedFourPart}'.",
                actualSha256, pkgName, publisher, version, architecture);
        }

        // Finally, verify Windows Authenticode signature & certificate publisher (never rely on checksum alone).
        PackageSignatureVerificationResult sigResult = _signatureVerifier.Verify(packageFilePath, ExpectedPublisher);
        if (!sigResult.IsTrusted)
        {
            return new UpdatePackageValidationResult(
                false,
                sigResult.Message,
                actualSha256, pkgName, publisher, version, architecture, sigResult.SignerSubject);
        }

        return new UpdatePackageValidationResult(
            true,
            $"Verified Synora {expectedFourPart} ({ExpectedArchitecture}) package signature and checksum.",
            actualSha256, pkgName, publisher, version, architecture, sigResult.SignerSubject);
    }
}
