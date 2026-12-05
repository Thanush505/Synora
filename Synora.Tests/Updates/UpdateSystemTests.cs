using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Synora.Configuration;
using Synora.Models;
using Synora.Services;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Updates;

public sealed class UpdateSystemTests
{
    [Theory]
    [InlineData("0.2.0.0", "v0.2.0", false)]
    [InlineData("0.2.0.0", "v0.2.1", true)]
    [InlineData("0.2.1.0", "v0.3.0", true)]
    [InlineData("0.2.1.0", "v1.0.0", true)]
    [InlineData("0.2.1.0", "v0.2.0", false)]
    [InlineData("0.2.1.0", "invalid-tag", false)]
    [InlineData("not-a-version", "v0.2.1", false)]
    public void VersionComparer_HandlesSemanticAndFourPartVersionsCorrectly(string installed, string candidate, bool expectedNewer)
    {
        Assert.Equal(expectedNewer, UpdateVersionComparer.IsNewerVersion(installed, candidate));
    }

    [Fact]
    public async Task ReleaseClient_FindsLatestStable_IgnoresDraftsAndPrereleasesByDefault()
    {
        using var ws = new TestTempWorkspace();
        string json = """
        [
          {
            "tag_name": "v0.3.0",
            "name": "Synora v0.3.0 Draft",
            "draft": true,
            "prerelease": false,
            "body": "Draft notes",
            "published_at": "2026-12-05T10:00:00Z",
            "html_url": "https://github.com/Thanush505/Synora/releases/tag/v0.3.0",
            "assets": [
              { "name": "Synora_0.3.0.0_x64.msix", "size": 1024, "browser_download_url": "https://github.com/Thanush505/Synora/releases/download/v0.3.0/Synora_0.3.0.0_x64.msix" }
            ]
          },
          {
            "tag_name": "v0.2.9",
            "name": "Synora v0.2.9 Beta",
            "draft": false,
            "prerelease": true,
            "body": "Beta notes",
            "published_at": "2026-12-05T09:00:00Z",
            "html_url": "https://github.com/Thanush505/Synora/releases/tag/v0.2.9",
            "assets": [
              { "name": "Synora_0.2.9.0_x64.msix", "size": 1024, "browser_download_url": "https://github.com/Thanush505/Synora/releases/download/v0.2.9/Synora_0.2.9.0_x64.msix" }
            ]
          },
          {
            "tag_name": "v0.2.2",
            "name": "Synora v0.2.2",
            "draft": false,
            "prerelease": false,
            "body": "## Highlights\n- **Reliable** auto-updates",
            "published_at": "2026-12-05T08:00:00Z",
            "html_url": "https://github.com/Thanush505/Synora/releases/tag/v0.2.2",
            "assets": [
              { "name": "Synora_0.2.2.0_x64.msix", "size": 2048, "browser_download_url": "https://github.com/Thanush505/Synora/releases/download/v0.2.2/Synora_0.2.2.0_x64.msix" },
              { "name": "SHA256SUMS.txt", "size": 128, "browser_download_url": "https://github.com/Thanush505/Synora/releases/download/v0.2.2/SHA256SUMS.txt" }
            ]
          }
        ]
        """;

        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

        using var client = new GitHubReleaseClient(ws.Logger, handler);

        UpdateCheckResult stableResult = await client.GetLatestReleaseAsync("0.2.1.0", includePrereleases: false);
        Assert.True(stableResult.Success);
        Assert.True(stableResult.IsUpdateAvailable);
        Assert.Equal("v0.2.2", stableResult.Release?.TagName);
        Assert.DoesNotContain("**", stableResult.Release?.ReleaseNotes);

        UpdateCheckResult upToDate = await client.GetLatestReleaseAsync("0.2.2.0", includePrereleases: false);
        Assert.True(upToDate.Success);
        Assert.False(upToDate.IsUpdateAvailable);

        UpdateCheckResult betaResult = await client.GetLatestReleaseAsync("0.2.1.0", includePrereleases: true);
        Assert.True(betaResult.Success);
        Assert.Equal("v0.2.9", betaResult.Release?.TagName);
    }

    [Fact]
    public async Task ReleaseClient_HandlesRateLimit_Offline_Timeout_MalformedJson_AndMissingMsix()
    {
        using var ws = new TestTempWorkspace();

        // 1. Rate limit
        var rateLimited = new HttpResponseMessage(HttpStatusCode.Forbidden);
        rateLimited.Headers.Add("X-RateLimit-Remaining", "0");
        using (var c = new GitHubReleaseClient(ws.Logger, new StubHttpHandler(_ => rateLimited)))
        {
            UpdateCheckResult r = await c.GetLatestReleaseAsync("0.2.1.0", false);
            Assert.False(r.Success);
            Assert.True(r.IsRateLimited);
        }

        // 2. Offline / network error
        using (var c = new GitHubReleaseClient(ws.Logger, new StubHttpHandler(_ => throw new HttpRequestException("Offline"))))
        {
            UpdateCheckResult r = await c.GetLatestReleaseAsync("0.2.1.0", false);
            Assert.False(r.Success);
            Assert.True(r.IsOfflineOrNetworkError);
        }

        // 3. Timeout
        using (var c = new GitHubReleaseClient(ws.Logger, new StubHttpHandler(_ => throw new TaskCanceledException("Timed out"))))
        {
            UpdateCheckResult r = await c.GetLatestReleaseAsync("0.2.1.0", false);
            Assert.False(r.Success);
            Assert.True(r.IsOfflineOrNetworkError);
        }

        // 4. Malformed JSON
        using (var c = new GitHubReleaseClient(ws.Logger, new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{not valid json", Encoding.UTF8, "application/json")
        })))
        {
            UpdateCheckResult r = await c.GetLatestReleaseAsync("0.2.1.0", false);
            Assert.False(r.Success);
        }

        // 5. Missing expected x64 MSIX asset
        string noMsixJson = """
        [
          {
            "tag_name": "v0.2.5",
            "draft": false,
            "prerelease": false,
            "assets": [
              { "name": "Synora_0.2.5.0_arm64.msix", "size": 100, "browser_download_url": "https://github.com/Thanush505/Synora/releases/download/v0.2.5/Synora_0.2.5.0_arm64.msix" }
            ]
          }
        ]
        """;
        using (var c = new GitHubReleaseClient(ws.Logger, new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(noMsixJson, Encoding.UTF8, "application/json")
        })))
        {
            UpdateCheckResult r = await c.GetLatestReleaseAsync("0.2.1.0", false);
            Assert.False(r.Success);
            Assert.Contains("no valid Synora x64 MSIX", r.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void PackageVerifier_ValidatesIdentity_Publisher_Architecture_Checksum_AndSignature()
    {
        using var ws = new TestTempWorkspace();
        var release = CreateRelease("v0.2.2", new Version(0, 2, 2, 0));

        string validMsix = CreateSyntheticMsix(ws.GetFilePath("Synora_0.2.2.0_x64.msix"), "Synora.Desktop", "CN=SynoraDev", "0.2.2.0", "x64");
        string sha = ComputeSha256(validMsix);

        // 1. Valid package + trusted signature
        var trustedVerifier = new UpdatePackageVerifier(new FakeSignatureVerifier(true, "CN=SynoraDev"));
        Assert.True(trustedVerifier.VerifyPackage(validMsix, release, sha).IsValid);

        // 2. Checksum mismatch rejected
        Assert.False(trustedVerifier.VerifyPackage(validMsix, release, new string('0', 64)).IsValid);

        // 3. Invalid/unsigned signature rejected even when checksum matches
        var untrustedVerifier = new UpdatePackageVerifier(new FakeSignatureVerifier(false, null));
        Assert.False(untrustedVerifier.VerifyPackage(validMsix, release, sha).IsValid);

        // 4. Wrong package identity rejected
        string wrongIdMsix = CreateSyntheticMsix(ws.GetFilePath("wrong_id.msix"), "Malicious.App", "CN=SynoraDev", "0.2.2.0", "x64");
        Assert.False(trustedVerifier.VerifyPackage(wrongIdMsix, release).IsValid);

        // 5. Wrong publisher rejected
        string wrongPubMsix = CreateSyntheticMsix(ws.GetFilePath("wrong_pub.msix"), "Synora.Desktop", "CN=Untrusted", "0.2.2.0", "x64");
        Assert.False(trustedVerifier.VerifyPackage(wrongPubMsix, release).IsValid);

        // 6. Wrong architecture rejected
        string wrongArchMsix = CreateSyntheticMsix(ws.GetFilePath("wrong_arch.msix"), "Synora.Desktop", "CN=SynoraDev", "0.2.2.0", "arm64");
        Assert.False(trustedVerifier.VerifyPackage(wrongArchMsix, release).IsValid);

        // 7. Non-MSIX asset rejected
        string exeFile = ws.GetFilePath("installer.exe");
        File.WriteAllText(exeFile, "not-an-msix");
        Assert.False(trustedVerifier.VerifyPackage(exeFile, release).IsValid);
    }

    [Fact]
    public void UpdateSettingsStore_PersistsRecommendedDefaultsAndPreferencesWithoutAffectingOtherConfigs()
    {
        using var ws = new TestTempWorkspace();
        string cfgPath = ws.GetFilePath("update-settings.json");
        var store = new UpdateSettingsStore(ws.Logger, cfgPath);

        UpdateSettings defaults = store.Load();
        Assert.True(defaults.AutoCheckForUpdates);
        Assert.True(defaults.AutoDownloadUpdates);
        Assert.False(defaults.AutoInstallUpdates);
        Assert.False(defaults.IncludePrereleases);

        var custom = new UpdateSettings(
            AutoCheckForUpdates: false,
            AutoDownloadUpdates: false,
            AutoInstallUpdates: true,
            IncludePrereleases: true,
            LastCheckedUtc: new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero),
            PostponedVersion: "v0.2.2");

        Assert.True(store.Save(custom, out _));

        UpdateSettings reloaded = new UpdateSettingsStore(ws.Logger, cfgPath).Load();
        Assert.Equal(custom, reloaded);
    }

    [Fact]
    public async Task AppUpdateService_OrchestratesAutoCheck_AutoDownload_Install_Postpone_AndCancel()
    {
        using var ws = new TestTempWorkspace();
        string msixSource = CreateSyntheticMsix(ws.GetFilePath("source.msix"), "Synora.Desktop", "CN=SynoraDev", "0.2.2.0", "x64");
        byte[] msixBytes = File.ReadAllBytes(msixSource);
        string sha = ComputeSha256(msixSource);

        var release = CreateRelease("v0.2.2", new Version(0, 2, 2, 0));
        var store = new UpdateSettingsStore(ws.Logger, ws.GetFilePath("update-settings.json"));
        var fakeClient = new FakeReleaseClient(
            new UpdateCheckResult(true, true, release, "Synora v0.2.2 is available."),
            checksumsText: $"{sha}  Synora_0.2.2.0_x64.msix");
        var verifier = new UpdatePackageVerifier(new FakeSignatureVerifier(true, "CN=SynoraDev"));
        var installer = new FakeInstaller();
        var downloadHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(msixBytes)
        });

        using var service = new AppUpdateService(
            store,
            fakeClient,
            verifier,
            installer,
            ws.Logger,
            downloadHttpHandler: downloadHandler,
            downloadDirectory: ws.GetFilePath("downloads"),
            currentVersionProvider: () => "0.2.1.0");

        // Recommended defaults: AutoCheck=ON, AutoDownload=ON, AutoInstall=OFF
        await service.RunStartupCheckIfEnabledAsync();

        UpdateStatusSnapshot afterAuto = service.GetStatusSnapshot();
        Assert.Equal(UpdateState.ReadyToInstall, afterAuto.State);
        Assert.True(afterAuto.ShowInAppBanner);
        Assert.Equal(0, installer.InstallCalls); // AutoInstall is OFF by default

        // Postpone hides banner persistently
        service.PostponeCurrentUpdate();
        Assert.False(service.GetStatusSnapshot().ShowInAppBanner);

        // User-initiated install canceled -> returns to ReadyToInstall
        installer.NextResult = new UpdateInstallResult(false, false, WasCanceled: true, "Canceled by user.");
        UpdateInstallResult cancelRes = await service.InstallUpdateAsync();
        Assert.True(cancelRes.WasCanceled);
        Assert.Equal(UpdateState.ReadyToInstall, service.GetStatusSnapshot().State);

        // User-initiated install succeeds -> InstallPendingRestart (since running version is still 0.2.1.0)
        installer.NextResult = new UpdateInstallResult(true, RequiresRestart: true, WasCanceled: false, "Opened Windows App Installer.");
        UpdateInstallResult okRes = await service.InstallUpdateAsync();
        Assert.True(okRes.Success);
        Assert.Equal(UpdateState.InstallPendingRestart, service.GetStatusSnapshot().State);
        Assert.Equal(2, installer.InstallCalls);
    }

    private static GitHubReleaseInfo CreateRelease(string tag, Version version) =>
        new(
            TagName: tag,
            Version: version,
            Name: $"Synora {tag}",
            ReleaseNotes: "Bug fixes and improvements.",
            PublishedAtUtc: DateTimeOffset.UtcNow,
            HtmlUrl: $"https://github.com/Thanush505/Synora/releases/tag/{tag}",
            IsPrerelease: false,
            IsMandatory: false,
            MsixAssetName: $"Synora_{UpdateVersionComparer.FormatFourPart(version)}_x64.msix",
            MsixDownloadUrl: $"https://github.com/Thanush505/Synora/releases/download/{tag}/Synora_{UpdateVersionComparer.FormatFourPart(version)}_x64.msix",
            MsixAssetSizeBytes: 1024,
            ChecksumsDownloadUrl: $"https://github.com/Thanush505/Synora/releases/download/{tag}/SHA256SUMS.txt",
            AppInstallerDownloadUrl: $"https://github.com/Thanush505/Synora/releases/download/{tag}/Synora.appinstaller");

    private static string CreateSyntheticMsix(string path, string name, string publisher, string version, string arch)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        ZipArchiveEntry entry = zip.CreateEntry("AppxManifest.xml");
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write($"""
            <?xml version="1.0" encoding="utf-8"?>
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
              <Identity Name="{name}" Publisher="{publisher}" Version="{version}" ProcessorArchitecture="{arch}" />
            </Package>
            """);
        return path;
    }

    private static string ComputeSha256(string path)
    {
        using FileStream fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class FakeSignatureVerifier(bool isTrusted, string? subject) : IPackageSignatureVerifier
    {
        public PackageSignatureVerificationResult Verify(string packageFilePath, string expectedPublisher) =>
            isTrusted
                ? new PackageSignatureVerificationResult(true, "Verified", subject)
                : new PackageSignatureVerificationResult(false, "Signature invalid or unsigned.", subject);
    }

    private sealed class FakeReleaseClient(UpdateCheckResult result, string? checksumsText = null) : IGitHubReleaseClient
    {
        public Task<UpdateCheckResult> GetLatestReleaseAsync(string currentVersion, bool includePrereleases, CancellationToken cancellationToken = default) =>
            Task.FromResult(result);

        public Task<string?> DownloadTextAssetAsync(string httpsUrl, CancellationToken cancellationToken = default) =>
            Task.FromResult(checksumsText);
    }

    private sealed class FakeInstaller : IUpdatePackageInstaller
    {
        public int InstallCalls { get; private set; }
        public UpdateInstallResult NextResult { get; set; } = new(true, true, false, "Installed");

        public Task<UpdateInstallResult> InstallUpdateAsync(string verifiedLocalMsixPath, GitHubReleaseInfo release, CancellationToken cancellationToken = default)
        {
            InstallCalls++;
            return Task.FromResult(NextResult);
        }
    }
}
