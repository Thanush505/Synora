using Synora.Logging;
using Synora.Models;

namespace Synora.Tests.TestUtilities;

/// <summary>
/// Creates a unique, isolated temporary directory and logger per test and removes all files on Dispose.
/// Ensures tests never read, write, or pollute real Synora configuration, credentials, or logs.
/// </summary>
internal sealed class TestTempWorkspace : IDisposable
{
    public string RootDirectory { get; }
    public string LogFilePath { get; }
    public AppLogger Logger { get; }

    public TestTempWorkspace()
    {
        RootDirectory = Path.Combine(
            Path.GetTempPath(),
            "SynoraTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(RootDirectory);

        LogFilePath = Path.Combine(RootDirectory, "logs", "synora-test.log");
        Logger = new AppLogger(LogFilePath);
    }

    public string GetFilePath(string relativeName) =>
        Path.Combine(RootDirectory, relativeName);

    public string ReadLogText() =>
        File.Exists(LogFilePath) ? File.ReadAllText(LogFilePath) : string.Empty;

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(RootDirectory))
            {
                Directory.Delete(RootDirectory, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup of OS temp directory.
        }
    }
}

internal static class TestNotificationFactory
{
    public static CapturedNotification Create(
        uint id = 1,
        string? aumid = "Contoso.Mail_12345!App",
        string? displayName = "Contoso Mail",
        NotificationCaptureOrigin origin = NotificationCaptureOrigin.LiveEvent,
        string? title = "Synthetic Title",
        string? body = "Synthetic Body") =>
        new(
            NotificationId: id,
            NormalizedId: id != 0 ? $"win:{id}" : string.Empty,
            DeduplicationKey: $"key:{id}",
            AppUserModelId: aumid,
            AppDisplayName: displayName,
            Title: title,
            Body: body,
            NotificationTimestampUtc: new DateTimeOffset(2026, 11, 25, 9, 0, 0, TimeSpan.Zero),
            CapturedAtUtc: new DateTimeOffset(2026, 11, 25, 9, 0, 1, TimeSpan.Zero),
            Origin: origin);
}
