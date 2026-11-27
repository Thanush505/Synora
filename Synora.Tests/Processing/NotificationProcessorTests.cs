using Synora.Models;
using Synora.Services;

namespace Synora.Tests.Processing;

public sealed class NotificationProcessorTests
{
    [Fact]
    public void Process_NormalizesContentAndGeneratesWinId()
    {
        var processor = new NotificationProcessor();
        var raw = new RawNotificationData(
            NotificationId: 404,
            AppUserModelId: "  Contoso.App_123!App  ",
            AppDisplayName: "  Contoso  ",
            TextElements: ["  Alert Title\r\n  ", "  First line\rSecond line  ", "   "],
            RawCreationTime: new DateTimeOffset(2026, 11, 25, 14, 30, 0, TimeSpan.FromHours(5.5)),
            CapturedAtUtc: new DateTimeOffset(2026, 11, 25, 9, 0, 5, TimeSpan.Zero),
            Origin: NotificationCaptureOrigin.LiveEvent);

        NotificationProcessingResult result = processor.Process(raw);

        Assert.Equal(NotificationProcessingOutcome.Accepted, result.Outcome);
        Assert.NotNull(result.Notification);
        Assert.Equal("win:404", result.Notification!.NormalizedId);
        Assert.Equal("Contoso.App_123!App", result.Notification.AppUserModelId);
        Assert.Equal("Contoso", result.Notification.AppDisplayName);
        Assert.Equal("Alert Title", result.Notification.Title);
        Assert.Equal("First line\nSecond line", result.Notification.Body);
        Assert.Equal(TimeSpan.Zero, result.Notification.NotificationTimestampUtc!.Value.Offset);
    }

    [Theory]
    [InlineData("Microsoft.YourPhone_8wekyb3d8bbwe!App", "Phone Link")]
    [InlineData(null, "Phone Link")]
    [InlineData(null, "Your Phone")]
    public void Process_ExcludesPhoneLinkSources(string? aumid, string? displayName)
    {
        var processor = new NotificationProcessor();
        var raw = new RawNotificationData(
            NotificationId: 10,
            AppUserModelId: aumid,
            AppDisplayName: displayName,
            TextElements: ["Title", "Body"],
            RawCreationTime: DateTimeOffset.UtcNow,
            CapturedAtUtc: DateTimeOffset.UtcNow,
            Origin: NotificationCaptureOrigin.LiveEvent);

        NotificationProcessingResult result = processor.Process(raw);

        Assert.Equal(NotificationProcessingOutcome.Excluded, result.Outcome);
        Assert.Null(result.Notification);
    }

    [Fact]
    public void Process_ZeroNotificationId_ComputesDeterministicFallbackId()
    {
        var processor = new NotificationProcessor();
        var ts = new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);
        var raw = new RawNotificationData(0, "Contoso.App", "Contoso", ["Title", "Body"], ts, ts, NotificationCaptureOrigin.LiveEvent);

        NotificationProcessingResult r1 = processor.Process(raw);
        NotificationProcessingResult r2 = processor.Process(raw);

        Assert.Equal(NotificationProcessingOutcome.Accepted, r1.Outcome);
        Assert.StartsWith("win-fallback:", r1.Notification!.NormalizedId);
        Assert.Equal(r1.Notification.NormalizedId, r2.Notification!.NormalizedId);
    }

    [Fact]
    public void Process_NullOrEmptyMetadata_ReturnsInvalid()
    {
        var processor = new NotificationProcessor();
        Assert.Equal(NotificationProcessingOutcome.Invalid, processor.Process(null).Outcome);

        var empty = new RawNotificationData(0, null, null, [], null, DateTimeOffset.UtcNow, NotificationCaptureOrigin.LiveEvent);
        Assert.Equal(NotificationProcessingOutcome.Invalid, processor.Process(empty).Outcome);
    }
}
