using System.Net;
using System.Text;
using Synora.Configuration;
using Synora.Models;
using Synora.Protocol;
using Synora.Services;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Protocol;

public sealed class DeliveryAbstractionAndProtocolTests
{
    [Fact]
    public async Task NtfyDeliveryTargetAdapter_PreservesNtfyDeliveryAndValidation()
    {
        using var ws = new TestTempWorkspace();
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var deliveryService = new NtfyDeliveryService(ws.Logger, handler);

        var settings = new NtfySettings(true, "https://ntfy.example.test", "synora-topic");
        INotificationDeliveryTarget target = new NtfyDeliveryTargetAdapter(
            deliveryService,
            () => (settings, null));

        Assert.Equal("ntfy", target.TargetName);
        Assert.True(target.ValidateConfiguration().IsValid);

        DeliveryTargetResult result = await target.DeliverAsync(TestNotificationFactory.Create(501));
        Assert.True(result.Success);
        Assert.Equal(200, result.HttpStatusCode);
        Assert.Equal("ntfy", result.TargetName);
    }

    [Fact]
    public async Task NtfyDeliveryTargetAdapter_RespectsCancellationBeforeSend()
    {
        using var ws = new TestTempWorkspace();
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var deliveryService = new NtfyDeliveryService(ws.Logger, handler);

        var settings = new NtfySettings(true, "https://ntfy.example.test", "synora-topic");
        INotificationDeliveryTarget target = new NtfyDeliveryTargetAdapter(deliveryService, () => (settings, null));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        DeliveryTargetResult result = await target.DeliverAsync(TestNotificationFactory.Create(502), cts.Token);
        Assert.False(result.Success);
        Assert.True(result.IsCanceled);
        Assert.Equal(0, result.AttemptCount);
    }

    [Fact]
    public void ProtocolV1Serializer_ProducesValidUtcJsonAndRoundTrips()
    {
        var notif = TestNotificationFactory.Create(
            123,
            aumid: "Microsoft.VisualStudioCode",
            displayName: "Visual Studio Code",
            title: "Build Succeeded",
            body: "All checks passed.");

        NotificationSerializationResult result = NotificationProtocolV1Serializer.Serialize(
            notif,
            sourceDeviceId: "win-device-01",
            messageId: "msg-001");

        Assert.True(result.Success);
        Assert.NotNull(result.Json);
        Assert.True(result.ByteCount <= NotificationPayloadSizePolicy.Default.MaxPayloadBytes);
        Assert.False(result.WasTruncated);

        Assert.True(NotificationProtocolV1Serializer.TryDeserialize(result.Json, out var parsed, out string? error));
        Assert.Null(error);
        Assert.Equal("1", parsed!.ProtocolVersion);
        Assert.Equal("msg-001", parsed.MessageId);
        Assert.Equal("win:123", parsed.NotificationId);
        Assert.Equal(TimeSpan.Zero, parsed.Timestamps.CreatedUtc.Offset);
    }

    [Fact]
    public void ProtocolV1Serializer_OversizedUnicodeAndEmojiBody_TruncatesWithinByteBudgetSafely()
    {
        // Mix of 4-byte UTF-8 emojis and multibyte CJK characters to verify byte-accurate rune truncation.
        string longEmojiBody = string.Concat(Enumerable.Repeat("🚀🔔日本語テスト", 350));
        var notif = TestNotificationFactory.Create(
            777,
            title: "Alert Title 🎉",
            body: longEmojiBody);

        var policy = new NotificationPayloadSizePolicy(MaxPayloadBytes: 900);
        NotificationSerializationResult result = NotificationProtocolV1Serializer.Serialize(
            notif,
            sourceDeviceId: "win-device-01",
            sizePolicy: policy,
            messageId: "msg-emoji");

        Assert.True(result.Success);
        Assert.True(result.WasTruncated);
        Assert.True(result.ByteCount <= 900);
        Assert.Equal(Encoding.UTF8.GetByteCount(result.Json!), result.ByteCount);
        Assert.True(NotificationProtocolV1Serializer.TryDeserialize(result.Json, out var parsed, out _));
        Assert.Equal("msg-emoji", parsed!.MessageId);
        Assert.Equal("win:777", parsed.NotificationId);
        Assert.EndsWith("…", parsed.Content.Body);
    }

    [Fact]
    public void ProtocolV1Serializer_MetadataExceedsTinyBudget_ReturnsClearFailureWithoutStrippingMetadata()
    {
        var notif = TestNotificationFactory.Create(1, title: "Hi", body: "Body");
        var tinyPolicy = new NotificationPayloadSizePolicy(MaxPayloadBytes: 64);

        NotificationSerializationResult result = NotificationProtocolV1Serializer.Serialize(
            notif,
            sourceDeviceId: "win-device-01",
            sizePolicy: tinyPolicy);

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
        Assert.DoesNotContain("Hi", result.ErrorMessage);
        Assert.DoesNotContain("Body", result.ErrorMessage);
    }

    [Fact]
    public void ProtocolV1Serializer_RejectsMalformedJsonAndUnsupportedVersion()
    {
        Assert.False(NotificationProtocolV1Serializer.TryDeserialize("{not-json", out _, out _));
        Assert.False(NotificationProtocolV1Serializer.TryDeserialize("{\"protocolVersion\":\"99\"}", out _, out _));
    }

    [Fact]
    public void PairingPayloadGenerator_CreatesUniqueTokens_ValidatesExpiration_AndSerializesQrUri()
    {
        var now = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        PairingPayloadV1 p1 = PairingPayloadGenerator.Create("https://relay.synora.test", "win-1", "My PC", TimeSpan.FromMinutes(5), now);
        PairingPayloadV1 p2 = PairingPayloadGenerator.Create("https://relay.synora.test", "win-1", "My PC", TimeSpan.FromMinutes(5), now);

        Assert.NotEqual(p1.PairingToken, p2.PairingToken);
        Assert.NotEqual(p1.PairingSessionId, p2.PairingSessionId);
        Assert.NotNull(p1.ManualCode);
        Assert.Equal(8, p1.ManualCode!.Length);

        string qrUri = PairingPayloadGenerator.ToQrUri(p1);
        Assert.StartsWith("synora://pair?v=1&", qrUri);

        string json = PairingPayloadGenerator.ToJson(p1);
        Assert.True(PairingPayloadGenerator.ParseAndValidateJson(json, now.AddMinutes(4)).IsValid);
        Assert.False(PairingPayloadGenerator.ParseAndValidateJson(json, now.AddMinutes(6)).IsValid);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
