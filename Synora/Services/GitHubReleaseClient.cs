using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Synora.Configuration;
using Synora.Logging;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Contract for discovering Synora releases from GitHub Releases over HTTPS.
/// </summary>
public interface IGitHubReleaseClient
{
    Task<UpdateCheckResult> GetLatestReleaseAsync(
        string currentVersion,
        bool includePrereleases,
        CancellationToken cancellationToken = default);

    Task<string?> DownloadTextAssetAsync(string httpsUrl, CancellationToken cancellationToken = default);
}

/// <summary>
/// Queries GitHub Releases over HTTPS, enforces strict asset & architecture validation,
/// filters drafts/prereleases, and handles offline/timeout/rate-limit/malformed-response failures cleanly.
/// </summary>
public sealed partial class GitHubReleaseClient : IGitHubReleaseClient, IDisposable
{
    public const string DefaultRepository = "Thanush505/Synora";
    public const string StableAppInstallerUrl = "https://github.com/Thanush505/Synora/releases/latest/download/Synora.appinstaller";

    private static readonly string[] AllowedAssetHosts =
    [
        "github.com",
        "api.github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "raw.githubusercontent.com"
    ];

    [GeneratedRegex(@"^Synora_(?<ver>\d+\.\d+\.\d+\.\d+)_x64\.msix$", RegexOptions.IgnoreCase)]
    private static partial Regex ExpectedMsixAssetRegex();

    private readonly AppLogger _logger;
    private readonly HttpClient _httpClient;
    private readonly string _releasesEndpoint;
    private bool _isDisposed;

    public GitHubReleaseClient(
        AppLogger logger,
        HttpMessageHandler? httpMessageHandler = null,
        string repository = DefaultRepository,
        TimeSpan? timeout = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _releasesEndpoint = $"https://api.github.com/repos/{repository}/releases?per_page=20";

        HttpMessageHandler handler = httpMessageHandler ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AllowAutoRedirect = true
        };

        _httpClient = new HttpClient(handler, disposeHandler: httpMessageHandler is null)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(15)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("Synora", AppMetadata.ReleaseVersion));
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public async Task<UpdateCheckResult> GetLatestReleaseAsync(
        string currentVersion,
        bool includePrereleases,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (!UpdateVersionComparer.TryParseVersion(currentVersion, out Version installedVersion))
        {
            return new UpdateCheckResult(
                false,
                false,
                null,
                $"Installed version '{currentVersion}' could not be parsed.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _releasesEndpoint);
            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.TooManyRequests
                || (response.StatusCode == HttpStatusCode.Forbidden && IsRateLimitExceeded(response)))
            {
                _logger.Warning("Updates", $"GitHub API rate limit encountered (HTTP {(int)response.StatusCode}).");
                return new UpdateCheckResult(
                    false,
                    false,
                    null,
                    "GitHub update check is temporarily rate-limited. Please try again in a few minutes.",
                    IsRateLimited: true);
            }

            if (!response.IsSuccessStatusCode)
            {
                int code = (int)response.StatusCode;
                _logger.Warning("Updates", $"GitHub Releases query failed with HTTP {code}.");
                return new UpdateCheckResult(
                    false,
                    false,
                    null,
                    $"Could not check GitHub Releases (HTTP {code}).");
            }

            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
            {
                return new UpdateCheckResult(false, false, null, "GitHub returned an empty release response.");
            }

            return ParseReleasesResponse(body, installedVersion, includePrereleases);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(false, false, null, "Update check was canceled.");
        }
        catch (TaskCanceledException)
        {
            _logger.Warning("Updates", "GitHub update check timed out.");
            return new UpdateCheckResult(
                false,
                false,
                null,
                "Update check timed out. Check your internet connection and try again.",
                IsOfflineOrNetworkError: true);
        }
        catch (HttpRequestException ex)
        {
            _logger.Warning("Updates", $"Network failure checking GitHub Releases: {ex.GetType().Name}.");
            return new UpdateCheckResult(
                false,
                false,
                null,
                "Unable to reach GitHub. Check your internet connection and try again.",
                IsOfflineOrNetworkError: true);
        }
        catch (JsonException ex)
        {
            _logger.Warning("Updates", $"Malformed GitHub Releases JSON: {ex.Message}");
            return new UpdateCheckResult(
                false,
                false,
                null,
                "Received invalid release metadata from GitHub.");
        }
        catch (Exception ex)
        {
            _logger.Error("Updates", "Unexpected error checking for updates.", ex);
            return new UpdateCheckResult(
                false,
                false,
                null,
                $"Unexpected update check error ({ex.GetType().Name}).");
        }
    }

    public async Task<string?> DownloadTextAssetAsync(string httpsUrl, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (!IsTrustedHttpsUrl(httpsUrl))
        {
            return null;
        }

        try
        {
            using HttpResponseMessage resp = await _httpClient.GetAsync(httpsUrl, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            return await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    internal static bool IsTrustedHttpsUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)
            || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string host = uri.Host;
        foreach (string allowed in AllowedAssetHosts)
        {
            if (host.Equals(allowed, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + allowed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private UpdateCheckResult ParseReleasesResponse(string json, Version installedVersion, bool includePrereleases)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return new UpdateCheckResult(false, false, null, "GitHub Releases response had an unexpected format.");
        }

        GitHubReleaseInfo? bestRelease = null;
        bool sawEligibleReleaseWithoutMsix = false;

        foreach (JsonElement rel in doc.RootElement.EnumerateArray())
        {
            if (rel.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            bool isDraft = rel.TryGetProperty("draft", out JsonElement draftProp) && draftProp.ValueKind == JsonValueKind.True;
            if (isDraft)
            {
                continue;
            }

            bool isPrerelease = rel.TryGetProperty("prerelease", out JsonElement preProp) && preProp.ValueKind == JsonValueKind.True;
            if (isPrerelease && !includePrereleases)
            {
                continue;
            }

            string tagName = GetString(rel, "tag_name");
            if (!UpdateVersionComparer.TryParseVersion(tagName, out Version releaseVersion))
            {
                continue;
            }

            (string? msixName, string? msixUrl, long msixSize, string? checksumsUrl, string? appInstallerUrl) =
                ExtractReleaseAssets(rel, releaseVersion);

            if (string.IsNullOrWhiteSpace(msixName) || string.IsNullOrWhiteSpace(msixUrl))
            {
                sawEligibleReleaseWithoutMsix = true;
                continue;
            }

            string releaseName = GetString(rel, "name");
            if (string.IsNullOrWhiteSpace(releaseName))
            {
                releaseName = $"Synora {tagName}";
            }

            string rawNotes = GetString(rel, "body");
            string cleanNotes = FormatReleaseNotes(rawNotes);
            bool isMandatory = rawNotes.Contains("[mandatory]", StringComparison.OrdinalIgnoreCase)
                || rawNotes.Contains("mandatory update", StringComparison.OrdinalIgnoreCase);

            DateTimeOffset? publishedAt = null;
            string pubRaw = GetString(rel, "published_at");
            if (DateTimeOffset.TryParse(pubRaw, out DateTimeOffset parsedPub))
            {
                publishedAt = parsedPub.ToUniversalTime();
            }

            string htmlUrl = GetString(rel, "html_url");
            if (!IsTrustedHttpsUrl(htmlUrl))
            {
                htmlUrl = $"https://github.com/{DefaultRepository}/releases/tag/{tagName}";
            }

            var candidate = new GitHubReleaseInfo(
                TagName: tagName,
                Version: releaseVersion,
                Name: releaseName,
                ReleaseNotes: cleanNotes,
                PublishedAtUtc: publishedAt,
                HtmlUrl: htmlUrl,
                IsPrerelease: isPrerelease,
                IsMandatory: isMandatory,
                MsixAssetName: msixName,
                MsixDownloadUrl: msixUrl,
                MsixAssetSizeBytes: msixSize,
                ChecksumsDownloadUrl: checksumsUrl,
                AppInstallerDownloadUrl: appInstallerUrl);

            if (bestRelease is null || UpdateVersionComparer.IsNewerVersion(bestRelease.Version, candidate.Version))
            {
                bestRelease = candidate;
            }
        }

        if (bestRelease is null)
        {
            if (sawEligibleReleaseWithoutMsix)
            {
                return new UpdateCheckResult(
                    false,
                    false,
                    null,
                    "A GitHub release was found, but no valid Synora x64 MSIX package asset was attached.");
            }

            return new UpdateCheckResult(
                true,
                false,
                null,
                "Synora is up to date.");
        }

        bool isNewer = UpdateVersionComparer.IsNewerVersion(installedVersion, bestRelease.Version);
        string message = isNewer
            ? $"Synora {bestRelease.TagName} is available."
            : $"Synora is up to date (v{UpdateVersionComparer.FormatFourPart(installedVersion)}).";

        return new UpdateCheckResult(
            Success: true,
            IsUpdateAvailable: isNewer,
            Release: bestRelease,
            Message: message);
    }

    private static (string? MsixName, string? MsixUrl, long MsixSize, string? ChecksumsUrl, string? AppInstallerUrl)
        ExtractReleaseAssets(JsonElement releaseObj, Version releaseVersion)
    {
        if (!releaseObj.TryGetProperty("assets", out JsonElement assetsEl) || assetsEl.ValueKind != JsonValueKind.Array)
        {
            return (null, null, 0, null, null);
        }

        string expectedFourPart = UpdateVersionComparer.FormatFourPart(releaseVersion);
        string? msixName = null;
        string? msixUrl = null;
        long msixSize = 0;
        string? checksumsUrl = null;
        string? appInstallerUrl = null;

        foreach (JsonElement asset in assetsEl.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string name = GetString(asset, "name");
            string downloadUrl = GetString(asset, "browser_download_url");
            if (string.IsNullOrWhiteSpace(name) || !IsTrustedHttpsUrl(downloadUrl))
            {
                continue;
            }

            Match msixMatch = ExpectedMsixAssetRegex().Match(name);
            if (msixMatch.Success)
            {
                string assetVer = msixMatch.Groups["ver"].Value;
                if (string.Equals(assetVer, expectedFourPart, StringComparison.OrdinalIgnoreCase))
                {
                    msixName = name;
                    msixUrl = downloadUrl;
                    if (asset.TryGetProperty("size", out JsonElement sizeEl) && sizeEl.TryGetInt64(out long s))
                    {
                        msixSize = s;
                    }
                }
            }
            else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                checksumsUrl = downloadUrl;
            }
            else if (name.Equals("Synora.appinstaller", StringComparison.OrdinalIgnoreCase))
            {
                appInstallerUrl = downloadUrl;
            }
        }

        return (msixName, msixUrl, msixSize, checksumsUrl, appInstallerUrl);
    }

    private static bool IsRateLimitExceeded(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? values))
        {
            foreach (string v in values)
            {
                if (string.Equals(v.Trim(), "0", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string GetString(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? string.Empty
            : string.Empty;

    internal static string FormatReleaseNotes(string rawMarkdown)
    {
        if (string.IsNullOrWhiteSpace(rawMarkdown))
        {
            return "No release notes were provided for this version.";
        }

        string normalized = rawMarkdown.Replace("\r\n", "\n").Trim();
        // Clean common markdown emphasis/headings so WinUI TextBlock renders readable notes cleanly.
        string[] lines = normalized.Split('\n');
        var formatted = new List<string>(lines.Length);

        foreach (string rawLine in lines)
        {
            string line = rawLine.TrimEnd();
            if (line.StartsWith("---", StringComparison.Ordinal))
            {
                continue;
            }

            line = Regex.Replace(line, @"^#{1,6}\s*", string.Empty);
            line = line.Replace("**", string.Empty).Replace("`", string.Empty);
            formatted.Add(line);
        }

        return string.Join(Environment.NewLine, formatted).Trim();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _httpClient.Dispose();
    }
}
