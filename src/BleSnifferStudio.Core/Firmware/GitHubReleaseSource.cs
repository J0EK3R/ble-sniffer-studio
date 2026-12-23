// Release source over the GitHub API (contract C3): lists the releases of the firmware repository and downloads manifest and image.
//
// This is the ONLY place that creates an HttpClient, and it is only used when the user asks (Check, Download) or opted in to the
// check at start. Everything it returns has been verified: tag format, asset names, download URL prefix, size caps, manifest
// rules, SHA-256 and UF2 structure. A failure is a FirmwareException with a message for the user, never a raw network error.

using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BleSnifferStudio.Firmware;

/// <summary>
/// Lists and downloads firmware releases from GitHub.
/// </summary>
public sealed partial class GitHubReleaseSource : IReleaseSource, IDisposable
{
    /// <summary>
    /// The list endpoint of the firmware repository (<c>releases/latest</c> would hide pre-releases).
    /// </summary>
    public const string ListUrl = "https://api.github.com/repos/" + FirmwareLimits.Repository + "/releases?per_page=30";

    /// <summary>
    /// Every download URL must start with this.
    /// </summary>
    public const string DownloadPrefix = "https://github.com/" + FirmwareLimits.Repository + "/releases/download/";

    private const int MaxListBytes = 2 * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly string _studioVersion;
    private readonly TimeSpan _listTimeout;
    private readonly TimeSpan _downloadTimeout;

    /// <summary>
    /// Creates the source.
    /// </summary>
    /// <param name="studioVersion">Version of this studio (the User-Agent and the <c>min_studio</c> check).</param>
    /// <param name="handler">The HTTP handler; null = the default (tests pass a fake).</param>
    /// <param name="listTimeout">Time limit of the list request; null = 10 s.</param>
    /// <param name="downloadTimeout">Time limit of each download; null = 60 s.</param>
    public GitHubReleaseSource(string studioVersion, HttpMessageHandler? handler = null, TimeSpan? listTimeout = null, TimeSpan? downloadTimeout = null)
    {
        _studioVersion = studioVersion;
        _listTimeout = listTimeout ?? TimeSpan.FromSeconds(10);
        _downloadTimeout = downloadTimeout ?? TimeSpan.FromSeconds(60);
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan; // the limits are applied per request
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ble-sniffer-studio/" + studioVersion); // nothing else is sent about the user
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    [GeneratedRegex(@"^v\d+\.\d+\.\d+$")]
    private static partial Regex TagFormat();

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseInfo>> ListAsync(bool includePrereleases, CancellationToken ct)
    {
        var bytes = await GetAsync(ListUrl, MaxListBytes, _listTimeout, ct);
        JsonArray list;
        try
        {
            list = JsonNode.Parse(bytes) as JsonArray ?? throw new FirmwareException(FirmwareError.NetworkError, "GitHub answered with something unexpected.");
        }
        catch (JsonException ex)
        {
            throw new FirmwareException(FirmwareError.NetworkError, "GitHub answered with something unexpected.", ex);
        }

        return [.. list.OfType<JsonObject>().Select(ToRelease).OfType<ReleaseInfo>()
            .Where(r => includePrereleases || !r.Prerelease)
            .OrderByDescending(r => FirmwareLimits.ParseVersion(r.Version))];
    }

    /// <inheritdoc />
    public async Task<FirmwarePackage> DownloadAsync(ReleaseInfo release, CancellationToken ct)
    {
        var manifestUrl = release.Assets.GetValueOrDefault("manifest.json") ?? throw new FirmwareException(FirmwareError.ManifestInvalid, "The release has no manifest.");
        var manifest = ReleaseManifest.Parse(System.Text.Encoding.UTF8.GetString(await GetAsync(manifestUrl, FirmwareLimits.MaxManifestBytes, _downloadTimeout, ct)));
        if (manifest.Version != release.Version)
        {
            throw new FirmwareException(FirmwareError.ManifestInvalid, "The release manifest is not usable (it belongs to another version).");
        }

        if (!manifest.IsUsableBy(_studioVersion))
        {
            throw new FirmwareException(FirmwareError.UpdateNeedsNewerStudio, $"This firmware needs ble-sniffer-studio {manifest.MinStudio} or newer.");
        }

        // the file comes from the sibling asset the manifest names, never from a URL inside the manifest
        var imageUrl = release.Assets.GetValueOrDefault(manifest.Uf2File) ?? throw new FirmwareException(FirmwareError.ManifestInvalid, "The release has no firmware file.");
        var bytes = await GetAsync(imageUrl, manifest.Uf2Size + 1, _downloadTimeout, ct);
        if (bytes.Length != manifest.Uf2Size || Convert.ToHexStringLower(SHA256.HashData(bytes)) != manifest.Sha256)
        {
            throw new FirmwareException(FirmwareError.HashMismatch, "The downloaded file does not match the release (size or SHA-256 differs).");
        }

        var image = Uf2Image.Parse(bytes);
        image.Verify(manifest);
        return new FirmwarePackage(image, manifest, manifest.Uf2File);
    }

    // A usable release, or null when it must be ignored (draft, wrong tag, assets missing or from elsewhere).
    private static ReleaseInfo? ToRelease(JsonObject release)
    {
        if (release["draft"]?.GetValue<bool>() == true || release["tag_name"]?.GetValue<string>() is not { } tag || !TagFormat().IsMatch(tag))
        {
            return null;
        }

        var assets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var asset in (release["assets"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (asset["name"]?.GetValue<string>() is { } name && asset["browser_download_url"]?.GetValue<string>() is { } url)
            {
                if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal))
                {
                    return null; // a URL that does not point into the repository: refuse the whole release
                }

                assets[name] = url;
            }
        }

        var version = tag[1..];
        var image = $"ble-sniffer-firmware-{version}-{FirmwareLimits.Board}.uf2";
        if (!assets.ContainsKey("manifest.json") || !assets.ContainsKey("SHA256SUMS") || !assets.ContainsKey(image))
        {
            return null;
        }

        DateTimeOffset? published = DateTimeOffset.TryParse(release["published_at"]?.GetValue<string>(), out var when) ? when : null;
        return new ReleaseInfo(version, release["prerelease"]?.GetValue<bool>() == true, published, assets);
    }

    // GET with a time limit and a size cap; every failure becomes a NetworkError.
    private async Task<byte[]> GetAsync(string url, int maxBytes, TimeSpan timeout, CancellationToken ct)
    {
        if (!url.StartsWith("https://", StringComparison.Ordinal))
        {
            throw new FirmwareException(FirmwareError.NetworkError, "Refusing a download address that is not https.");
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (response.StatusCode == HttpStatusCode.Forbidden && response.Headers.TryGetValues("X-RateLimit-Remaining", out var left) && left.FirstOrDefault() == "0")
            {
                throw new FirmwareException(FirmwareError.NetworkError, "Could not reach GitHub (rate limit reached, try again later).");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new FirmwareException(FirmwareError.NetworkError, $"Could not reach GitHub (HTTP {(int)response.StatusCode}).");
            }

            if (response.Content.Headers.ContentLength > maxBytes)
            {
                throw new FirmwareException(FirmwareError.NetworkError, "The download is larger than allowed.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int n;
            while ((n = await stream.ReadAsync(chunk, limit.Token)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > maxBytes)
                {
                    throw new FirmwareException(FirmwareError.NetworkError, "The download is larger than allowed.");
                }
            }

            return buffer.ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new FirmwareException(FirmwareError.NetworkError, "Could not reach GitHub (timed out).");
        }
        catch (HttpRequestException ex)
        {
            throw new FirmwareException(FirmwareError.NetworkError, $"Could not reach GitHub ({ex.Message}).", ex);
        }
    }
}
