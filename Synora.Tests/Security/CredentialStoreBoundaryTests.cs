using Synora.Configuration;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Security;

public sealed class CredentialStoreBoundaryTests
{
    [Fact]
    public async Task SaveLoadAndRemove_WithIsolatedFakeProtector_NeverWritesPlaintextOrLogsSecret()
    {
        using var ws = new TestTempWorkspace();
        string credPath = ws.GetFilePath("config/ntfy-token.dpapi");
        string settingsPath = ws.GetFilePath("config/ntfy-settings.json");

        var store = new NtfyCredentialStore(ws.Logger, credPath, new XorFakeTokenProtector());
        var settingsStore = new NtfySettingsStore(ws.Logger, settingsPath);

        Assert.False(store.HasStoredCredentialFile());
        CredentialLoadResult missing = await store.LoadTokenAsync();
        Assert.True(missing.Success);
        Assert.False(missing.Exists);

        const string dummyToken = "tk_unit_test_synthetic_token_987654";
        (bool saved, string? saveError) = await store.SaveTokenAsync(dummyToken);
        Assert.True(saved);
        Assert.Null(saveError);
        Assert.True(store.HasStoredCredentialFile());

        // Ordinary settings file stores only boolean metadata, never the token value.
        var settings = new NtfySettings(true, "https://ntfy.example.test", "topic", NtfyAuthMode.BearerToken, HasStoredToken: true);
        Assert.True(settingsStore.Save(settings, out _));
        Assert.DoesNotContain(dummyToken, File.ReadAllText(settingsPath));

        // Credential file contains transformed bytes, not raw UTF-8 token.
        byte[] rawFileBytes = await File.ReadAllBytesAsync(credPath);
        Assert.DoesNotContain(dummyToken, System.Text.Encoding.UTF8.GetString(rawFileBytes));

        CredentialLoadResult loaded = await store.LoadTokenAsync();
        Assert.True(loaded.Success);
        Assert.True(loaded.Exists);
        Assert.Equal(dummyToken, loaded.Token);

        // Logs never contain the token.
        Assert.DoesNotContain(dummyToken, ws.ReadLogText());

        // Removing token deletes credential file without deleting ntfy-settings.json.
        Assert.True(store.RemoveToken(out string? removeError));
        Assert.Null(removeError);
        Assert.False(store.HasStoredCredentialFile());
        Assert.True(File.Exists(settingsPath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("token with spaces")]
    [InlineData("token\nwithnewline")]
    public async Task SaveTokenAsync_InvalidFormat_RejectedBeforeWritingFile(string invalidToken)
    {
        using var ws = new TestTempWorkspace();
        string credPath = ws.GetFilePath("config/ntfy-token.dpapi");
        var store = new NtfyCredentialStore(ws.Logger, credPath, new XorFakeTokenProtector());

        (bool saved, string? error) = await store.SaveTokenAsync(invalidToken);

        Assert.False(saved);
        Assert.NotNull(error);
        Assert.False(File.Exists(credPath));
    }

    [Fact]
    public async Task LoadTokenAsync_EmptyFileOrProtectorFailure_FailsSafelyWithoutThrowing()
    {
        using var ws = new TestTempWorkspace();
        string credPath = ws.GetFilePath("ntfy-token.dpapi");
        await File.WriteAllBytesAsync(credPath, []);

        var store = new NtfyCredentialStore(ws.Logger, credPath, new XorFakeTokenProtector());
        CredentialLoadResult emptyResult = await store.LoadTokenAsync();
        Assert.False(emptyResult.Success);
        Assert.True(emptyResult.Exists);
        Assert.Null(emptyResult.Token);

        await File.WriteAllBytesAsync(credPath, [1, 2, 3, 4]);
        var failingStore = new NtfyCredentialStore(ws.Logger, credPath, new ThrowingTokenProtector());
        CredentialLoadResult failedDecrypt = await failingStore.LoadTokenAsync();
        Assert.False(failedDecrypt.Success);
        Assert.Null(failedDecrypt.Token);
    }

    private sealed class XorFakeTokenProtector : ITokenDataProtector
    {
        public Task<byte[]> ProtectAsync(byte[] plainBytes) =>
            Task.FromResult(plainBytes.Select(static b => (byte)(b ^ 0x5A)).ToArray());

        public Task<byte[]> UnprotectAsync(byte[] encryptedBytes) =>
            Task.FromResult(encryptedBytes.Select(static b => (byte)(b ^ 0x5A)).ToArray());
    }

    private sealed class ThrowingTokenProtector : ITokenDataProtector
    {
        public Task<byte[]> ProtectAsync(byte[] plainBytes) =>
            throw new InvalidOperationException("Simulated encryption error");

        public Task<byte[]> UnprotectAsync(byte[] encryptedBytes) =>
            throw new InvalidOperationException("Simulated decryption error");
    }
}

/// <summary>
/// Windows-specific integration test verifying real Windows user-scoped DPAPI (LOCAL=user)
/// in an isolated temporary directory using only a synthetic dummy token.
/// </summary>
public sealed class CredentialStoreWindowsDpapiTests
{
    [Fact]
    [Trait("Category", "WindowsDpapi")]
    public async Task WindowsDpapi_ProtectsAndUnprotectsSyntheticTokenInIsolatedTempDir()
    {
        using var ws = new TestTempWorkspace();
        string credPath = ws.GetFilePath("dpapi/ntfy-token.dpapi");
        var store = new NtfyCredentialStore(ws.Logger, credPath);

        const string syntheticToken = "tk_dpapi_windows_integration_dummy_token";
        (bool saved, string? error) = await store.SaveTokenAsync(syntheticToken);

        Assert.True(saved);
        Assert.Null(error);

        byte[] onDisk = await File.ReadAllBytesAsync(credPath);
        Assert.NotEmpty(onDisk);
        Assert.DoesNotContain(syntheticToken, System.Text.Encoding.UTF8.GetString(onDisk));

        CredentialLoadResult loaded = await store.LoadTokenAsync();
        Assert.True(loaded.Success);
        Assert.Equal(syntheticToken, loaded.Token);
        Assert.DoesNotContain(syntheticToken, ws.ReadLogText());
    }
}
