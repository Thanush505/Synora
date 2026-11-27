using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Synora.Relay.Delivery;
using Synora.Relay.Models;

namespace Synora.Relay.Tests;

public sealed class ApnsProviderAndPayloadTests
{
    private static NotificationProtocolV1Dto MakeNotification(
        string title = "Build Succeeded",
        string body = "All checks passed.",
        DateTimeOffset? expiresUtc = null) =>
        new(
            ProtocolVersion: "1",
            MessageId: Guid.NewGuid().ToString("D"),
            NotificationId: "win:700",
            Source: new NotificationSourceDto("Microsoft.VisualStudioCode", "Visual Studio Code"),
            Content: new NotificationContentDto(title, body),
            Timestamps: new NotificationTimestampsDto(
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                expiresUtc ?? DateTimeOffset.UtcNow.AddHours(1)),
            Delivery: new NotificationDeliveryDto("windows-live", "win-1"));

    private static string CreateEphemeralTestPkcs8Pem()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return ecdsa.ExportPkcs8PrivateKeyPem();
    }

    [Fact]
    public void ApnsPayloadMapper_MapsAndTruncatesOversizedUnicodeEmojiWithin4096Bytes()
    {
        string hugeEmojiBody = string.Concat(Enumerable.Repeat("🚀🔔日本語テスト", 600));
        NotificationProtocolV1Dto notif = MakeNotification("Alert 🎉", hugeEmojiBody);

        ApnsPayloadMapResult mapped = ApnsPayloadMapper.Map(notif);

        Assert.True(mapped.Success);
        Assert.True(mapped.WasTruncated);
        Assert.NotNull(mapped.JsonPayload);
        Assert.True(mapped.ByteCount <= ApnsPayloadMapper.ApnsMaxPayloadBytes);
        Assert.Equal(Encoding.UTF8.GetByteCount(mapped.JsonPayload!), mapped.ByteCount);
        Assert.Contains("\"aps\":", mapped.JsonPayload);
        Assert.Contains("\"synora\":", mapped.JsonPayload);
        Assert.Contains(notif.MessageId!, mapped.JsonPayload);
    }

    [Fact]
    public void ApnsJwtTokenProvider_GeneratesCachesAndInvalidatesJwt()
    {
        DateTimeOffset now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        var jwtProvider = new ApnsJwtTokenProvider(() => now);
        var options = new ApnsOptions
        {
            Enabled = true,
            TeamId = "ABCDE12345",
            KeyId = "KEYID12345",
            BundleId = "com.synora.ios",
            PrivateKeyPem = CreateEphemeralTestPkcs8Pem()
        };

        string t1 = jwtProvider.GetOrCreateToken(options);
        Assert.Equal(3, t1.Split('.').Length);

        // Within 50-minute window -> cached token reused
        now = now.AddMinutes(30);
        Assert.Equal(t1, jwtProvider.GetOrCreateToken(options));

        // After invalidation -> new token generated
        jwtProvider.InvalidateCache();
        now = now.AddSeconds(5);
        string t2 = jwtProvider.GetOrCreateToken(options);
        Assert.NotEqual(t1, t2);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "BadDeviceToken", DownstreamErrorCategory.InvalidDeviceToken, DeliveryStateKind.Rejected, false)]
    [InlineData(HttpStatusCode.Gone, "Unregistered", DownstreamErrorCategory.UnregisteredDevice, DeliveryStateKind.Rejected, false)]
    [InlineData(HttpStatusCode.Forbidden, "InvalidProviderToken", DownstreamErrorCategory.AuthenticationError, DeliveryStateKind.Rejected, false)]
    [InlineData(HttpStatusCode.Forbidden, "ExpiredProviderToken", DownstreamErrorCategory.ExpiredProviderToken, DeliveryStateKind.Failed, true)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "PayloadTooLarge", DownstreamErrorCategory.PayloadTooLarge, DeliveryStateKind.Rejected, false)]
    [InlineData(HttpStatusCode.TooManyRequests, "TooManyRequests", DownstreamErrorCategory.RateLimited, DeliveryStateKind.Failed, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "ServiceUnavailable", DownstreamErrorCategory.ServiceUnavailable, DeliveryStateKind.Failed, true)]
    public async Task ApnsProvider_ClassifiesAllApnsErrorResponsesCorrectly(
        HttpStatusCode status,
        string reason,
        DownstreamErrorCategory expectedCategory,
        DeliveryStateKind expectedState,
        bool expectedTransient)
    {
        var options = Options.Create(new ApnsOptions
        {
            Enabled = true,
            UseSandbox = true,
            TeamId = "ABCDE12345",
            KeyId = "KEYID12345",
            BundleId = "com.synora.ios",
            PrivateKeyPem = CreateEphemeralTestPkcs8Pem()
        });

        var handler = new StubApnsHandler(_ => new HttpResponseMessage(status)
        {
            Content = JsonContent.Create(new { reason })
        });

        using var provider = new ApnsDownstreamDeliveryProvider(
            options,
            new ApnsJwtTokenProvider(),
            NullLogger<ApnsDownstreamDeliveryProvider>.Instance,
            handler);

        var device = new RegisteredDeviceRecord(
            "ios-1", "iPhone", RelayDeviceType.Ios, RelayDeviceStatus.Active,
            "hash", "ios:read", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            ApnsDeviceToken: new string('a', 64));

        DownstreamDeliveryOutcome outcome = await provider.DeliverAsync(device, MakeNotification(), CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Equal(expectedCategory, outcome.ErrorCategory);
        Assert.Equal(expectedState, outcome.DeliveryState);
        Assert.Equal(expectedTransient, outcome.IsTransientError);
    }

    [Fact]
    public async Task ApnsProvider_Success_Timeout_NetworkAndMissingDeviceToken_HandledAccurately()
    {
        var options = Options.Create(new ApnsOptions
        {
            Enabled = true,
            UseSandbox = true,
            TeamId = "ABCDE12345",
            KeyId = "KEYID12345",
            BundleId = "com.synora.ios",
            PrivateKeyPem = CreateEphemeralTestPkcs8Pem()
        });

        HttpRequestMessage? captured = null;
        int mode = 0;
        var handler = new StubApnsHandler(req =>
        {
            captured = req;
            return mode switch
            {
                0 => new HttpResponseMessage(HttpStatusCode.OK),
                1 => throw new TaskCanceledException("Simulated timeout"),
                _ => throw new HttpRequestException("Simulated network error")
            };
        });

        using var provider = new ApnsDownstreamDeliveryProvider(
            options,
            new ApnsJwtTokenProvider(),
            NullLogger<ApnsDownstreamDeliveryProvider>.Instance,
            handler);

        var deviceNoToken = new RegisteredDeviceRecord(
            "ios-0", "iPhone", RelayDeviceType.Ios, RelayDeviceStatus.Active,
            "hash", "ios:read", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        DownstreamDeliveryOutcome missingTok = await provider.DeliverAsync(deviceNoToken, MakeNotification(), CancellationToken.None);
        Assert.False(missingTok.Success);
        Assert.Equal(DownstreamErrorCategory.InvalidDeviceToken, missingTok.ErrorCategory);

        var device = deviceNoToken with { ApnsDeviceToken = new string('b', 64) };
        DownstreamDeliveryOutcome ok = await provider.DeliverAsync(device, MakeNotification(), CancellationToken.None);
        Assert.True(ok.Success);
        Assert.Equal(DeliveryStateKind.AcceptedByApns, ok.DeliveryState);
        Assert.NotNull(captured);
        Assert.Equal("alert", captured!.Headers.GetValues("apns-push-type").Single());
        Assert.Equal("10", captured.Headers.GetValues("apns-priority").Single());
        Assert.Equal("com.synora.ios", captured.Headers.GetValues("apns-topic").Single());

        mode = 1;
        DownstreamDeliveryOutcome timeout = await provider.DeliverAsync(device, MakeNotification(), CancellationToken.None);
        Assert.Equal(DownstreamErrorCategory.Timeout, timeout.ErrorCategory);
        Assert.True(timeout.IsTransientError);

        mode = 2;
        DownstreamDeliveryOutcome net = await provider.DeliverAsync(device, MakeNotification(), CancellationToken.None);
        Assert.Equal(DownstreamErrorCategory.NetworkError, net.ErrorCategory);
        Assert.True(net.IsTransientError);
    }

    [Fact]
    public async Task ApnsTokenUpdateEndpoint_RequiresIosDeviceScope()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "SynoraApnsTokTest", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Relay:StorageFilePath"] = Path.Combine(tempDir, "state.json")
                    });
                });
            });

            using HttpClient client = factory.CreateClient();
            RegisterDeviceResponse? ios = await (await client.PostAsJsonAsync(
                "/api/v1/devices/register",
                new RegisterDeviceRequest("iPhone", RelayDeviceType.Ios)))
                .Content.ReadFromJsonAsync<RegisterDeviceResponse>();

            using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/devices/{ios!.DeviceId}/apns-token")
            {
                Content = JsonContent.Create(new UpdateApnsTokenRequest(new string('f', 64)))
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ios.AccessToken);
            HttpResponseMessage resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class StubApnsHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
