// Tests of the GitHub release source and the firmware store. No network: a fake HTTP handler serves the "GitHub" answers.

using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using BleSnifferStudio.Firmware;
using BleSnifferStudio.Simulation;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class FirmwareSourceTests : IDisposable
{
    private const string Dl = GitHubReleaseSource.DownloadPrefix;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bss-store-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    // Serves canned answers; records every request.
    private sealed class FakeHttp : HttpMessageHandler
    {
        public Dictionary<string, (HttpStatusCode Status, byte[] Body)> Routes { get; } = [];

        public List<string> Requests { get; } = [];

        public Exception? Throw { get; set; }

        public TimeSpan Delay { get; set; }

        public Dictionary<string, string> Headers { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!.ToString());
            Headers["User-Agent"] = request.Headers.UserAgent.ToString();
            if (Throw is not null)
            {
                throw Throw;
            }

            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, ct);
            }

            var (status, body) = Routes.GetValueOrDefault(request.RequestUri.ToString(), (HttpStatusCode.NotFound, []));
            return new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
        }
    }

    private static JsonObject Release(string version, bool pre = false, bool draft = false, string? tag = null, bool complete = true, string prefix = Dl)
    {
        var assets = new JsonArray();
        void Add(string name) => assets.Add(new JsonObject { ["name"] = name, ["browser_download_url"] = $"{prefix}v{version}/{name}" });
        Add($"ble-sniffer-firmware-{version}-nrf52840_mdk_usb_dongle.uf2");
        Add("manifest.json");
        if (complete)
        {
            Add("SHA256SUMS");
        }

        return new JsonObject
        {
            ["tag_name"] = tag ?? "v" + version, ["prerelease"] = pre, ["draft"] = draft, ["published_at"] = "2026-12-23T10:00:00Z", ["assets"] = assets,
        };
    }

    private static FakeHttp Serving(params JsonObject[] releases)
    {
        var http = new FakeHttp();
        http.Routes[GitHubReleaseSource.ListUrl] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes(new JsonArray(releases.Select(r => (JsonNode)r).ToArray()).ToJsonString()));
        foreach (var r in releases)
        {
            var version = r["tag_name"]!.GetValue<string>().TrimStart('v');
            if (FirmwareLimits.ParseVersion(version) is null)
            {
                continue;
            }

            var image = SimulatedFirmware.Image(version);
            http.Routes[$"{Dl}v{version}/manifest.json"] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes(SimulatedFirmware.ManifestJson(version, image)));
            http.Routes[$"{Dl}v{version}/ble-sniffer-firmware-{version}-nrf52840_mdk_usb_dongle.uf2"] = (HttpStatusCode.OK, image);
        }

        return http;
    }

    private static GitHubReleaseSource Source(FakeHttp http, string studio = "0.6.0", TimeSpan? timeout = null) =>
        new(studio, http, timeout, timeout);

    [Fact]
    public async Task TheNewestStableReleaseComesFirstAndPreReleasesAreHidden()
    {
        var http = Serving(Release("2.2.0"), Release("2.3.0", pre: true), Release("2.1.0"));
        using var source = Source(http);

        var stable = await source.ListAsync(false, default);
        var all = await source.ListAsync(true, default);

        Assert.Equal(["2.2.0", "2.1.0"], stable.Select(r => r.Version));
        Assert.Equal(["2.3.0", "2.2.0", "2.1.0"], all.Select(r => r.Version));
        Assert.True(all[0].Prerelease);
        Assert.All(http.Requests, r => Assert.StartsWith("https://api.github.com/repos/J0EK3R/ble-sniffer-firmware/", r));
        Assert.Equal("ble-sniffer-studio/0.6.0", http.Headers["User-Agent"]); // nothing else identifies the user
    }

    [Fact]
    public async Task DraftsIncompleteReleasesBadTagsAndForeignUrlsAreIgnored()
    {
        var http = Serving(Release("2.2.0"), Release("2.4.0", draft: true), Release("2.5.0", complete: false), Release("2.6.0", tag: "release-2.6"),
            Release("2.7.0", prefix: "https://evil.example/releases/download/"), Release("2.8.0", tag: "v2.8.0-rc1"));
        using var source = Source(http);

        Assert.Equal(["2.2.0"], (await source.ListAsync(true, default)).Select(r => r.Version));
    }

    [Fact]
    public async Task NoReleasesIsAnEmptyListNotAnError()
    {
        using var source = Source(Serving());
        Assert.Empty(await source.ListAsync(true, default));
    }

    [Fact]
    public async Task ADownloadIsVerifiedAndReturned()
    {
        var http = Serving(Release("2.2.0"));
        using var source = Source(http);
        var release = (await source.ListAsync(false, default))[0];

        var package = await source.DownloadAsync(release, default);

        Assert.Equal("2.2.0", package.ExpectedVersion);
        Assert.Equal("ble-sniffer-firmware-2.2.0-nrf52840_mdk_usb_dongle.uf2", package.FileName);
        Assert.Equal(188, package.Image.Blocks);
    }

    private async Task<FirmwareError> DownloadFailureAsync(FakeHttp http, string studio = "0.6.0", string version = "2.2.0")
    {
        using var source = Source(http, studio);
        var release = (await source.ListAsync(true, default)).Single(r => r.Version == version);
        return (await Assert.ThrowsAsync<FirmwareException>(() => source.DownloadAsync(release, default))).Code;
    }

    [Fact]
    public async Task AnImageWithTheWrongHashIsRefused()
    {
        var http = Serving(Release("2.2.0"));
        var key = $"{Dl}v2.2.0/ble-sniffer-firmware-2.2.0-nrf52840_mdk_usb_dongle.uf2";
        var bytes = http.Routes[key].Body.ToArray();
        bytes[500] ^= 1;
        http.Routes[key] = (HttpStatusCode.OK, bytes);

        Assert.Equal(FirmwareError.HashMismatch, await DownloadFailureAsync(http));
    }

    [Fact]
    public async Task AManifestThatNeedsANewerStudioIsRefused()
    {
        var http = Serving(Release("2.2.0"));
        http.Routes[$"{Dl}v2.2.0/manifest.json"] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes(SimulatedFirmware.ManifestJson("2.2.0", SimulatedFirmware.Image("2.2.0"), "9.0.0")));

        Assert.Equal(FirmwareError.UpdateNeedsNewerStudio, await DownloadFailureAsync(http));
    }

    [Fact]
    public async Task AManifestOfAnotherVersionIsRefused()
    {
        var http = Serving(Release("2.2.0"));
        http.Routes[$"{Dl}v2.2.0/manifest.json"] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes(SimulatedFirmware.ManifestJson("2.9.0", SimulatedFirmware.Image("2.9.0"))));

        Assert.Equal(FirmwareError.ManifestInvalid, await DownloadFailureAsync(http));
    }

    [Fact]
    public async Task AnOversizeManifestIsRefused()
    {
        var http = Serving(Release("2.2.0"));
        http.Routes[$"{Dl}v2.2.0/manifest.json"] = (HttpStatusCode.OK, new byte[FirmwareLimits.MaxManifestBytes + 1]);

        Assert.Equal(FirmwareError.NetworkError, await DownloadFailureAsync(http));
    }

    [Fact]
    public async Task AnOversizeImageIsRefused()
    {
        var http = Serving(Release("2.2.0"));
        http.Routes[$"{Dl}v2.2.0/ble-sniffer-firmware-2.2.0-nrf52840_mdk_usb_dongle.uf2"] = (HttpStatusCode.OK, new byte[96256 + 512]);

        Assert.Equal(FirmwareError.NetworkError, await DownloadFailureAsync(http));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task HttpErrorsAreNetworkErrors(HttpStatusCode status)
    {
        var http = new FakeHttp();
        http.Routes[GitHubReleaseSource.ListUrl] = (status, []);
        using var source = Source(http);

        var error = await Assert.ThrowsAsync<FirmwareException>(() => source.ListAsync(false, default));

        Assert.Equal(FirmwareError.NetworkError, error.Code);
        Assert.Contains(((int)status).ToString(), error.Message);
    }

    [Fact]
    public async Task OfflineAndTimeoutAreNetworkErrors()
    {
        var offline = new FakeHttp { Throw = new HttpRequestException("name resolution failed") };
        using (var source = Source(offline))
        {
            Assert.Equal(FirmwareError.NetworkError, (await Assert.ThrowsAsync<FirmwareException>(() => source.ListAsync(false, default))).Code);
        }

        var slow = new FakeHttp { Delay = TimeSpan.FromSeconds(5) };
        using (var source = Source(slow, timeout: TimeSpan.FromMilliseconds(100)))
        {
            var error = await Assert.ThrowsAsync<FirmwareException>(() => source.ListAsync(false, default));
            Assert.Contains("timed out", error.Message);
        }
    }

    [Fact]
    public async Task ACancelIsNotReportedAsANetworkError()
    {
        var slow = new FakeHttp { Delay = TimeSpan.FromSeconds(5) };
        using var source = Source(slow);
        using var cts = new CancellationTokenSource(100);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.ListAsync(false, cts.Token));
    }

    [Fact]
    public void TheStoreKeepsAReleaseAndLoadsItVerified()
    {
        var store = new FirmwareStore(_dir);
        var path = store.Save(SimulatedFirmware.Package("2.2.0"));

        Assert.EndsWith("ble-sniffer-firmware-2.2.0-nrf52840_mdk_usb_dongle.uf2", path);
        Assert.Equal(["2.2.0"], store.Versions());
        Assert.Equal(path, store.Load("2.2.0")!.SavedPath);
        Assert.Empty(Directory.GetFiles(_dir, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public void ADamagedStoredFileIsNotOffered()
    {
        var store = new FirmwareStore(_dir);
        var path = store.Save(SimulatedFirmware.Package("2.2.0"));
        var bytes = File.ReadAllBytes(path);
        bytes[300] ^= 1;
        File.WriteAllBytes(path, bytes);

        Assert.Null(store.Load("2.2.0"));
        Assert.Empty(store.Versions());
    }

    [Theory]
    [InlineData("../2.2.0")]
    [InlineData("latest")]
    [InlineData("")]
    public void OnlyAVersionBuildsAPath(string name) => Assert.Null(new FirmwareStore(_dir).Load(name));

    [Fact]
    public void NoCodeOutsideTheReleaseSourceCreatesAnHttpClient()
    {
        var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src"));
        Assert.True(Directory.Exists(src));
        var offenders = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".razor")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => !f.EndsWith("GitHubReleaseSource.cs") && File.ReadAllText(f).Contains("HttpClient"))
            .ToList();
        Assert.Empty(offenders);
    }
}
