using System.Net;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Synora.Relay.Delivery;
using Synora.Relay.Models;
using Synora.Relay.Security;
using Synora.Relay.Storage;

if (args.Contains("--healthcheck", StringComparer.OrdinalIgnoreCase))
{
    string probeUrl = Environment.GetEnvironmentVariable("SYNORA_HEALTHCHECK_URL") ?? "http://127.0.0.1:5080/health";
    try
    {
        using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        using var req = new HttpRequestMessage(HttpMethod.Get, probeUrl);
        req.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        using HttpResponseMessage resp = await hc.SendAsync(req);
        Environment.Exit(resp.IsSuccessStatusCode ? 0 : 1);
    }
    catch
    {
        Environment.Exit(1);
    }
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    string? trustedCidrs = builder.Configuration.GetValue<string>("Relay:TrustedProxyCidrs");
    if (!string.IsNullOrWhiteSpace(trustedCidrs))
    {
        foreach (string rawEntry in trustedCidrs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(rawEntry, out IPAddress? singleIp))
            {
                options.KnownProxies.Add(singleIp);
            }
            else if (System.Net.IPNetwork.TryParse(rawEntry, out System.Net.IPNetwork network))
            {
                options.KnownIPNetworks.Add(network);
            }
        }
    }
});

builder.Services.AddSingleton<IRelayStore>(sp =>
{
    string path = sp.GetRequiredService<IConfiguration>().GetValue<string>("Relay:StorageFilePath") ?? "data/relay-state.json";
    return new JsonFileRelayStore(path);
});
builder.Services.Configure<ApnsOptions>(builder.Configuration.GetSection("Relay:Apns"));
builder.Services.AddSingleton<RelayAuthService>();
builder.Services.AddSingleton<ApnsJwtTokenProvider>();
builder.Services.AddSingleton<MockDownstreamDeliveryProvider>();
builder.Services.AddSingleton<ApnsDownstreamDeliveryProvider>();
builder.Services.AddSingleton<IDownstreamDeliveryProvider>(sp =>
{
    IConfiguration cfg = sp.GetRequiredService<IConfiguration>();
    string provider = cfg.GetValue<string>("Relay:DeliveryProvider") ?? "Mock";
    bool apnsEnabled = cfg.GetValue<bool>("Relay:Apns:Enabled");
    if (string.Equals(provider, "APNs", StringComparison.OrdinalIgnoreCase) || apnsEnabled)
    {
        return sp.GetRequiredService<ApnsDownstreamDeliveryProvider>();
    }

    return sp.GetRequiredService<MockDownstreamDeliveryProvider>();
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("register", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = 10,
                QueueLimit = 0
            }));
    options.AddPolicy("pairing", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = 15,
                QueueLimit = 0
            }));
    options.AddPolicy("ingest", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = 120,
                QueueLimit = 0
            }));
});

var app = builder.Build();

app.UseForwardedHeaders();

IConfigurationSection relaySection = app.Configuration.GetSection("Relay");
int maxPayloadBytes = relaySection.GetValue<int?>("MaxPayloadBytes") ?? 3584;
int pairingTtlSeconds = relaySection.GetValue<int?>("PairingTtlSeconds") ?? 300;
int maxPairingAttempts = relaySection.GetValue<int?>("MaxPairingAttempts") ?? 5;
int maxDedupRecords = relaySection.GetValue<int?>("MaxDeduplicationRecords") ?? 5000;
bool allowInsecureHttp = relaySection.GetValue<bool?>("AllowInsecureHttpForDevelopment") ?? app.Environment.IsDevelopment();

if (!allowInsecureHttp)
{
    app.Use(async (context, next) =>
    {
        if (!context.Request.IsHttps)
        {
            context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
            await context.Response.WriteAsJsonAsync(new { error = "HTTPS is required in non-development environments." });
            return;
        }

        await next();
    });
}

app.UseRateLimiter();

// 1. Health Endpoint
app.MapGet("/health", (IDownstreamDeliveryProvider deliveryProvider, IOptions<ApnsOptions> apnsOptions) =>
{
    bool isApns = string.Equals(deliveryProvider.ProviderName, "APNs", StringComparison.OrdinalIgnoreCase);
    string apnsEnvironment = isApns
        ? (apnsOptions.Value.UseSandbox ? "sandbox" : "production")
        : "none";

    return Results.Ok(new
    {
        status = "healthy",
        service = "Synora.Relay",
        protocolVersion = "1",
        downstreamProvider = deliveryProvider.ProviderName,
        apnsConfigured = isApns && deliveryProvider.IsConfigured,
        apnsEnvironment
    });
});

// 2. Device Registration
app.MapPost("/api/v1/devices/register", (
    RegisterDeviceRequest request,
    IRelayStore store,
    ILoggerFactory loggerFactory) =>
{
    if (string.IsNullOrWhiteSpace(request.DeviceName) || request.DeviceName.Trim().Length > 100)
    {
        return Results.BadRequest(new { error = "DeviceName is required (1-100 characters)." });
    }

    string deviceId = Guid.NewGuid().ToString("D");
    string rawToken = RelayAuthService.GenerateCryptographicToken(32);
    string scope = RelayAuthService.DefaultScopeFor(request.DeviceType);
    DateTimeOffset now = DateTimeOffset.UtcNow;

    var record = new RegisteredDeviceRecord(
        DeviceId: deviceId,
        DeviceName: request.DeviceName.Trim(),
        DeviceType: request.DeviceType,
        Status: RelayDeviceStatus.Active,
        TokenHash: RelayAuthService.HashSecret(rawToken),
        TokenScope: scope,
        CreatedUtc: now,
        LastActivityUtc: now,
        ApnsDeviceToken: string.IsNullOrWhiteSpace(request.ApnsDeviceToken) ? null : request.ApnsDeviceToken.Trim());

    store.UpsertDevice(record);
    loggerFactory.CreateLogger("Relay.Devices").LogInformation(
        "Registered device DeviceId={DeviceId} Type={DeviceType} Scope={Scope}.",
        deviceId, request.DeviceType, scope);

    return Results.Created($"/api/v1/devices/{deviceId}", new RegisterDeviceResponse(
        deviceId, record.DeviceName, record.DeviceType, rawToken, scope, now));
}).RequireRateLimiting("register");

// 3. Initiate Pairing (Authenticated Windows Device)
app.MapPost("/api/v1/pairing/initiate", (
    InitiatePairingRequest? request,
    HttpContext httpContext,
    IRelayStore store,
    RelayAuthService auth,
    ILoggerFactory loggerFactory) =>
{
    AuthenticatedRelayDevice? caller = auth.AuthenticateBearerHeader(httpContext.Request.Headers.Authorization);
    if (caller is null)
    {
        return Results.Unauthorized();
    }

    if (caller.Device.DeviceType != RelayDeviceType.Windows || caller.Device.TokenScope != RelayAuthService.WindowsPublishScope)
    {
        return Results.Json(new { error = "Forbidden." }, statusCode: StatusCodes.Status403Forbidden);
    }

    int effectiveTtl = request?.TtlSeconds is > 0 and <= 900 ? request.TtlSeconds.Value : pairingTtlSeconds;
    DateTimeOffset now = DateTimeOffset.UtcNow;
    string sessionId = Guid.NewGuid().ToString("D");
    string pairingToken = RelayAuthService.GenerateCryptographicToken(32);
    string manualCode = RelayAuthService.GenerateManualCode(8);

    var session = new PairingSessionRecord(
        PairingSessionId: sessionId,
        WindowsDeviceId: caller.Device.DeviceId,
        PairingTokenHash: RelayAuthService.HashSecret(pairingToken),
        ManualCodeHash: RelayAuthService.HashSecret(manualCode.ToUpperInvariant()),
        CreatedUtc: now,
        ExpiresUtc: now.AddSeconds(effectiveTtl),
        Status: PairingSessionStatus.Pending,
        FailedAttempts: 0);

    store.UpsertPairingSession(session);
    loggerFactory.CreateLogger("Relay.Pairing").LogInformation(
        "Initiated pairing session SessionId={SessionId} WindowsDeviceId={DeviceId}.",
        sessionId, caller.Device.DeviceId);

    return Results.Ok(new InitiatePairingResponse(sessionId, pairingToken, manualCode, session.ExpiresUtc));
}).RequireRateLimiting("pairing");

// 4. Complete Pairing (iPhone presents single-use token or manual code)
app.MapPost("/api/v1/pairing/complete", (
    CompletePairingRequest request,
    IRelayStore store,
    ILoggerFactory loggerFactory) =>
{
    if (string.IsNullOrWhiteSpace(request.IosDeviceName) || request.IosDeviceName.Trim().Length > 100)
    {
        return Results.BadRequest(new { error = "IosDeviceName is required." });
    }

    PairingSessionRecord? session = null;
    bool usingToken = !string.IsNullOrWhiteSpace(request.PairingToken);
    bool usingCode = !string.IsNullOrWhiteSpace(request.ManualCode);

    if (!usingToken && !usingCode)
    {
        return Results.BadRequest(new { error = "Either PairingToken or ManualCode is required." });
    }

    if (!string.IsNullOrWhiteSpace(request.PairingSessionId))
    {
        session = store.GetPairingSession(request.PairingSessionId.Trim());
    }
    else if (usingCode)
    {
        string codeHash = RelayAuthService.HashSecret(request.ManualCode!.Trim().ToUpperInvariant());
        session = store.FindPendingPairingByManualCodeHash(codeHash);
    }

    if (session is null)
    {
        return Results.NotFound(new { error = "Pairing session not found." });
    }

    DateTimeOffset now = DateTimeOffset.UtcNow;
    if (session.Status != PairingSessionStatus.Pending)
    {
        return Results.Conflict(new { error = $"Pairing session is no longer active ({session.Status})." });
    }

    if (now >= session.ExpiresUtc)
    {
        store.UpsertPairingSession(session with { Status = PairingSessionStatus.Expired });
        return Results.BadRequest(new { error = "Pairing session has expired." });
    }

    bool secretMatches = usingToken
        ? RelayAuthService.ConstantTimeEqualsHex(RelayAuthService.HashSecret(request.PairingToken!.Trim()), session.PairingTokenHash)
        : RelayAuthService.ConstantTimeEqualsHex(RelayAuthService.HashSecret(request.ManualCode!.Trim().ToUpperInvariant()), session.ManualCodeHash);

    if (!secretMatches)
    {
        int nextAttempts = session.FailedAttempts + 1;
        PairingSessionStatus nextStatus = nextAttempts >= maxPairingAttempts
            ? PairingSessionStatus.LockedOut
            : PairingSessionStatus.Pending;

        store.UpsertPairingSession(session with { FailedAttempts = nextAttempts, Status = nextStatus });
        return Results.Unauthorized();
    }

    RegisteredDeviceRecord? windowsDevice = store.GetDevice(session.WindowsDeviceId);
    if (windowsDevice is null || windowsDevice.Status != RelayDeviceStatus.Active)
    {
        return Results.BadRequest(new { error = "Associated Windows device is unavailable or revoked." });
    }

    string iosDeviceId = Guid.NewGuid().ToString("D");
    string iosToken = RelayAuthService.GenerateCryptographicToken(32);

    var iosDevice = new RegisteredDeviceRecord(
        DeviceId: iosDeviceId,
        DeviceName: request.IosDeviceName.Trim(),
        DeviceType: RelayDeviceType.Ios,
        Status: RelayDeviceStatus.Active,
        TokenHash: RelayAuthService.HashSecret(iosToken),
        TokenScope: RelayAuthService.IosReadScope,
        CreatedUtc: now,
        LastActivityUtc: now,
        PairedWithDeviceId: windowsDevice.DeviceId,
        ApnsDeviceToken: string.IsNullOrWhiteSpace(request.ApnsDeviceToken) ? null : request.ApnsDeviceToken.Trim());

    // Revoke any previously paired active iOS device so displaced peers lose access immediately on re-pairing.
    if (!string.IsNullOrWhiteSpace(windowsDevice.PairedWithDeviceId))
    {
        RegisteredDeviceRecord? previousPeer = store.GetDevice(windowsDevice.PairedWithDeviceId);
        if (previousPeer is not null && previousPeer.Status == RelayDeviceStatus.Active)
        {
            store.UpsertDevice(previousPeer with
            {
                Status = RelayDeviceStatus.Revoked,
                PairedWithDeviceId = null,
                LastActivityUtc = now
            });
            loggerFactory.CreateLogger("Relay.Pairing").LogInformation(
                "Revoked displaced iOS peer DeviceId={DisplacedIosId} during re-pairing for WindowsDeviceId={WinId}.",
                previousPeer.DeviceId, windowsDevice.DeviceId);
        }
    }

    store.UpsertDevice(iosDevice);
    store.UpsertDevice(windowsDevice with { PairedWithDeviceId = iosDeviceId, LastActivityUtc = now });
    store.UpsertPairingSession(session with
    {
        Status = PairingSessionStatus.Completed,
        CompletedIosDeviceId = iosDeviceId
    });

    loggerFactory.CreateLogger("Relay.Pairing").LogInformation(
        "Completed pairing SessionId={SessionId} WindowsDeviceId={WinId} IosDeviceId={IosId}.",
        session.PairingSessionId, windowsDevice.DeviceId, iosDeviceId);

    return Results.Ok(new CompletePairingResponse(
        session.PairingSessionId,
        iosDeviceId,
        iosDevice.DeviceName,
        windowsDevice.DeviceId,
        windowsDevice.DeviceName,
        iosToken,
        iosDevice.TokenScope));
}).RequireRateLimiting("pairing");

// 5. Pairing Status (Authenticated Windows Device)
app.MapGet("/api/v1/pairing/{pairingSessionId}/status", (
    string pairingSessionId,
    HttpContext httpContext,
    IRelayStore store,
    RelayAuthService auth) =>
{
    AuthenticatedRelayDevice? caller = auth.AuthenticateBearerHeader(httpContext.Request.Headers.Authorization);
    if (caller is null)
    {
        return Results.Unauthorized();
    }

    PairingSessionRecord? session = store.GetPairingSession(pairingSessionId);
    if (session is null || !string.Equals(session.WindowsDeviceId, caller.Device.DeviceId, StringComparison.Ordinal))
    {
        return Results.NotFound();
    }

    string? iosName = session.CompletedIosDeviceId is not null
        ? store.GetDevice(session.CompletedIosDeviceId)?.DeviceName
        : null;

    return Results.Ok(new PairingStatusResponse(
        session.PairingSessionId,
        session.Status,
        session.ExpiresUtc,
        session.CompletedIosDeviceId,
        iosName));
});

// 5b. Cancel Pairing (Authenticated Windows Device)
app.MapPost("/api/v1/pairing/{pairingSessionId}/cancel", (
    string pairingSessionId,
    HttpContext httpContext,
    IRelayStore store,
    RelayAuthService auth,
    ILoggerFactory loggerFactory) =>
{
    AuthenticatedRelayDevice? caller = auth.AuthenticateBearerHeader(httpContext.Request.Headers.Authorization);
    if (caller is null)
    {
        return Results.Unauthorized();
    }

    PairingSessionRecord? session = store.GetPairingSession(pairingSessionId);
    if (session is null || !string.Equals(session.WindowsDeviceId, caller.Device.DeviceId, StringComparison.Ordinal))
    {
        return Results.NotFound();
    }

    if (session.Status != PairingSessionStatus.Pending)
    {
        return Results.Conflict(new { error = $"Pairing session cannot be canceled in state {session.Status}." });
    }

    store.UpsertPairingSession(session with { Status = PairingSessionStatus.Canceled });
    loggerFactory.CreateLogger("Relay.Pairing").LogInformation(
        "Canceled pairing session SessionId={SessionId} WindowsDeviceId={DeviceId}.",
        pairingSessionId, caller.Device.DeviceId);

    return Results.Ok(new { pairingSessionId, status = "Canceled" });
});

// 5c. Paired Device Summary (Authenticated Device)
app.MapGet("/api/v1/devices/paired", (
    HttpContext httpContext,
    IRelayStore store,
    RelayAuthService auth) =>
{
    AuthenticatedRelayDevice? caller = auth.AuthenticateBearerHeader(httpContext.Request.Headers.Authorization);
    if (caller is null)
    {
        return Results.Unauthorized();
    }

    if (string.IsNullOrWhiteSpace(caller.Device.PairedWithDeviceId))
    {
        return Results.Ok(new PairedDeviceSummaryResponse(false, null, null, null, null, null));
    }

    RegisteredDeviceRecord? peer = store.GetDevice(caller.Device.PairedWithDeviceId);
    if (peer is null)
    {
        return Results.Ok(new PairedDeviceSummaryResponse(false, null, null, null, null, null));
    }

    return Results.Ok(new PairedDeviceSummaryResponse(
        IsPaired: peer.Status == RelayDeviceStatus.Active,
        PairedDeviceId: peer.DeviceId,
        PairedDeviceName: peer.DeviceName,
        PairedDeviceStatus: peer.Status,
        PairedDeviceCreatedUtc: peer.CreatedUtc,
        PairedDeviceLastActivityUtc: peer.LastActivityUtc));
});

// 6. Revoke Device & Rotate Token
app.MapPost("/api/v1/devices/{deviceId}/revoke", (
    string deviceId,
    HttpContext httpContext,
    IRelayStore store,
    RelayAuthService auth,
    ILoggerFactory loggerFactory) =>
{
    AuthenticatedRelayDevice? caller = auth.AuthenticateBearerHeader(httpContext.Request.Headers.Authorization);
    if (caller is null)
    {
        return Results.Unauthorized();
    }

    bool isSelf = string.Equals(caller.Device.DeviceId, deviceId, StringComparison.Ordinal);
    bool isPairedPeer = string.Equals(caller.Device.PairedWithDeviceId, deviceId, StringComparison.Ordinal);
    if (!isSelf && !isPairedPeer)
    {
        return Results.Json(new { error = "Forbidden." }, statusCode: StatusCodes.Status403Forbidden);
    }

    RegisteredDeviceRecord? target = store.GetDevice(deviceId);
    if (target is null)
    {
        return Results.NotFound();
    }

    store.UpsertDevice(target with { Status = RelayDeviceStatus.Revoked, LastActivityUtc = DateTimeOffset.UtcNow });
    loggerFactory.CreateLogger("Relay.Devices").LogInformation("Revoked device DeviceId={DeviceId}.", deviceId);
    return Results.Ok(new { deviceId, status = "Revoked" });
});

app.MapPost("/api/v1/devices/{deviceId}/rotate-token", (
    string deviceId,
    HttpContext httpContext,
    IRelayStore store,
    RelayAuthService auth) =>
{
    AuthenticatedRelayDevice? caller = auth.AuthenticateBearerHeader(httpContext.Request.Headers.Authorization);
    if (caller is null)
    {
        return Results.Unauthorized();
    }

    if (!string.Equals(caller.Device.DeviceId, deviceId, StringComparison.Ordinal))
    {
        return Results.Json(new { error = "Forbidden." }, statusCode: StatusCodes.Status403Forbidden);
    }

    string nextToken = RelayAuthService.GenerateCryptographicToken(32);
    DateTimeOffset now = DateTimeOffset.UtcNow;
    store.UpsertDevice(caller.Device with { TokenHash = RelayAuthService.HashSecret(nextToken), LastActivityUtc = now });

    return Results.Ok(new RotateTokenResponse(deviceId, nextToken, caller.Device.TokenScope, now));
});

// 6b. Register/Update iOS APNs Device Token (Authenticated iOS Device)
app.MapPost("/api/v1/devices/{deviceId}/apns-token", (
    string deviceId,
    UpdateApnsTokenRequest request,
    HttpContext httpContext,
    IRelayStore store,
    RelayAuthService auth,
    ILoggerFactory loggerFactory) =>
{
    AuthenticatedRelayDevice? caller = auth.AuthenticateBearerHeader(httpContext.Request.Headers.Authorization);
    if (caller is null)
    {
        return Results.Unauthorized();
    }

    if (!string.Equals(caller.Device.DeviceId, deviceId, StringComparison.Ordinal)
        || caller.Device.DeviceType != RelayDeviceType.Ios)
    {
        return Results.Json(new { error = "Forbidden." }, statusCode: StatusCodes.Status403Forbidden);
    }

    if (string.IsNullOrWhiteSpace(request.ApnsDeviceToken) || request.ApnsDeviceToken.Trim().Length < 32)
    {
        return Results.BadRequest(new { error = "A valid APNs device token is required." });
    }

    store.UpsertDevice(caller.Device with
    {
        ApnsDeviceToken = request.ApnsDeviceToken.Trim(),
        LastActivityUtc = DateTimeOffset.UtcNow
    });

    loggerFactory.CreateLogger("Relay.Devices").LogInformation("Updated APNs device token for DeviceId={DeviceId}.", deviceId);
    return Results.Ok(new { deviceId, apnsRegistered = true });
});

// 7. Notification Ingestion (Protocol v1)
app.MapPost("/api/v1/notifications", async (
    HttpContext httpContext,
    IRelayStore store,
    RelayAuthService auth,
    IDownstreamDeliveryProvider deliveryProvider,
    ILoggerFactory loggerFactory,
    CancellationToken cancellationToken) =>
{
    AuthenticatedRelayDevice? caller = auth.AuthenticateBearerHeader(httpContext.Request.Headers.Authorization);
    if (caller is null)
    {
        return Results.Unauthorized();
    }

    if (caller.Device.DeviceType != RelayDeviceType.Windows || caller.Device.TokenScope != RelayAuthService.WindowsPublishScope)
    {
        return Results.Json(new { error = "Forbidden." }, statusCode: StatusCodes.Status403Forbidden);
    }

    using var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8);
    string rawBody = await reader.ReadToEndAsync(cancellationToken);
    int byteCount = Encoding.UTF8.GetByteCount(rawBody);
    if (byteCount == 0)
    {
        return Results.BadRequest(new { error = "Empty notification payload." });
    }

    if (byteCount > maxPayloadBytes)
    {
        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    }

    NotificationProtocolV1Dto? payload;
    try
    {
        payload = System.Text.Json.JsonSerializer.Deserialize<NotificationProtocolV1Dto>(rawBody);
    }
    catch
    {
        return Results.BadRequest(new { error = "Malformed JSON payload." });
    }

    if (payload is null || !string.Equals(payload.ProtocolVersion, "1", StringComparison.Ordinal))
    {
        return Results.BadRequest(new { error = "Unsupported or missing protocolVersion (expected '1')." });
    }

    if (string.IsNullOrWhiteSpace(payload.MessageId)
        || string.IsNullOrWhiteSpace(payload.NotificationId)
        || payload.Timestamps is null
        || payload.Content is null
        || (string.IsNullOrWhiteSpace(payload.Content.Title) && string.IsNullOrWhiteSpace(payload.Content.Body)))
    {
        return Results.BadRequest(new { error = "Notification payload missing required protocol fields." });
    }

    DateTimeOffset now = DateTimeOffset.UtcNow;
    if (now >= payload.Timestamps.ExpiresUtc)
    {
        return Results.BadRequest(new { error = "Notification has already expired." });
    }

    if (string.IsNullOrWhiteSpace(caller.Device.PairedWithDeviceId))
    {
        return Results.Conflict(new { error = "Windows device is not paired with an iOS device." });
    }

    RegisteredDeviceRecord? targetIos = store.GetDevice(caller.Device.PairedWithDeviceId);
    if (targetIos is null || targetIos.Status != RelayDeviceStatus.Active)
    {
        return Results.Conflict(new { error = "Paired iOS device is missing or revoked." });
    }

    var audit = new DeliveryAuditRecord(
        MessageId: payload.MessageId,
        NotificationId: payload.NotificationId,
        SourceDeviceId: caller.Device.DeviceId,
        TargetDeviceId: targetIos.DeviceId,
        Outcome: "Accepted",
        RecordedUtc: now,
        ExpiresUtc: payload.Timestamps.ExpiresUtc);

    bool isNew = store.TryRecordDeliveryIfNew(audit, maxDedupRecords);
    if (!isNew)
    {
        loggerFactory.CreateLogger("Relay.Ingest").LogInformation(
            "Duplicate notification ignored MessageId={MessageId} NotificationId={NotificationId}.",
            payload.MessageId, payload.NotificationId);
        return Results.Ok(new NotificationIngestResponse(payload.MessageId, "DuplicateIgnored", true, deliveryProvider.ProviderName));
    }

    DownstreamDeliveryOutcome outcome = await deliveryProvider.DeliverAsync(targetIos, payload, cancellationToken);
    if (!outcome.Success)
    {
        if (outcome.IsTransientError)
        {
            // Release deduplication reservation on transient downstream failure so bounded client retries can re-attempt delivery.
            store.RemoveDelivery(payload.MessageId);
        }
        else
        {
            store.UpdateDeliveryOutcome(
                payload.MessageId,
                outcome: "Rejected",
                deliveryState: outcome.DeliveryState.ToString(),
                errorCategory: outcome.ErrorCategory.ToString());
        }

        int failureStatus = outcome.ErrorCategory switch
        {
            DownstreamErrorCategory.PayloadTooLarge => StatusCodes.Status413PayloadTooLarge,
            DownstreamErrorCategory.InvalidPayload => StatusCodes.Status400BadRequest,
            DownstreamErrorCategory.RateLimited => StatusCodes.Status429TooManyRequests,
            DownstreamErrorCategory.InvalidDeviceToken or DownstreamErrorCategory.UnregisteredDevice => StatusCodes.Status422UnprocessableEntity,
            _ => StatusCodes.Status502BadGateway
        };
        return Results.Json(
            new
            {
                messageId = payload.MessageId,
                status = outcome.DeliveryState.ToString(),
                errorCategory = outcome.ErrorCategory.ToString(),
                detail = outcome.StatusMessage
            },
            statusCode: failureStatus);
    }

    store.UpdateDeliveryOutcome(
        payload.MessageId,
        outcome: "Accepted",
        deliveryState: outcome.DeliveryState.ToString(),
        errorCategory: outcome.ErrorCategory.ToString());

    return Results.Accepted(value: new NotificationIngestResponse(
        payload.MessageId,
        outcome.DeliveryState.ToString(),
        IsDuplicate: false,
        outcome.ProviderName));
}).RequireRateLimiting("ingest");

app.Run();

public partial class Program;
