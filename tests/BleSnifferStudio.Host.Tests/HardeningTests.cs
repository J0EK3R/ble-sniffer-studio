// Damaged secret store, failed live apply, response headers and the Host allow-list.

using System.Net;
using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

/// <summary>
/// Robustness and hardening rules of the settings and the listener.
/// </summary>
public sealed class HardeningTests
{
    /// <summary>
    /// A secret store that fails like a damaged one until a new value is written.
    /// </summary>
    private sealed class BrokenStore : ISecretStore
    {
        private string? _value;

        public bool Broken { get; set; } = true;

        public Exception Failure { get; set; } = new UnauthorizedAccessException("denied");

        public string? Read(string name) => Broken ? throw Failure : _value;

        public void Write(string name, string value)
        {
            _value = value;
            Broken = false;
        }

        public void Delete(string name)
        {
            _value = null;
            Broken = false;
        }
    }

    private sealed class StoreModule(ISecretStore store) : Autofac.Module
    {
        protected override void Load(ContainerBuilder builder) => builder.RegisterInstance(store).As<ISecretStore>().ExternallyOwned();
    }

    private static string TempDir() => Directory.CreateTempSubdirectory("bss-hard-").FullName;

    /// <summary>
    /// A damaged secret store never stops the application (MQTT off), the page says so and a new password repairs it.
    /// </summary>
    [Fact]
    public async Task DamagedSecretStoreDoesNotStopTheApplication()
    {
        var store = new BrokenStore();
        await using var rig = await HostRig.StartAsync(web: true, tweak: s => s.DataDir = TempDir(), modules: new StoreModule(store));
        var service = rig.App.Container.Resolve<ISettingsAccess>();

        var view = service.MqttPassword();
        Assert.True(view.Unreadable);
        Assert.False(view.Stored);

        var repaired = await service.SetMqttPasswordAsync("new-password", false);
        Assert.True(repaired.Ok, repaired.Message);
        Assert.Equal(new MqttPasswordView(false, true), service.MqttPassword());
    }

    /// <summary>
    /// The same for a store that cannot be decrypted (the Windows kind of failure).
    /// </summary>
    [Fact]
    public async Task UndecryptableSecretIsReportedAsUnreadable()
    {
        var store = new BrokenStore { Failure = new System.Security.Cryptography.CryptographicException("cannot decrypt") };
        await using var rig = await HostRig.StartAsync(web: true, tweak: s => s.DataDir = TempDir(), modules: new StoreModule(store));
        Assert.True(rig.App.Container.Resolve<ISettingsAccess>().MqttPassword().Unreadable);
    }

    /// <summary>
    /// A live apply that fails after the file was written is reported as "saved, but not applied", not thrown.
    /// </summary>
    [Fact]
    public async Task FailedLiveApplyIsReportedNotThrown()
    {
        var store = new BrokenStore { Broken = false, Failure = new InvalidOperationException("store gone") };
        var dir = TempDir();
        await using var rig = await HostRig.StartAsync(web: true, tweak: s =>
        {
            s.DataDir = dir;
            s.Mqtt = SettingsLoader.Build([], null, dir).Mqtt;
        }, modules: new StoreModule(store));
        store.Broken = true;
        var outcome = await rig.App.Container.Resolve<ISettingsAccess>().SaveAsync(new Dictionary<string, string> { ["mqtt.prefix"] = "other" }, false);
        Assert.True(outcome.Ok);
        Assert.Contains("but not applied", outcome.Message);
        Assert.Contains("prefix = \"other\"", File.ReadAllText(Path.Combine(dir, "config.toml")));
    }

    /// <summary>
    /// The stored password is only used for the broker and user it was saved for; another host needs a typed password.
    /// </summary>
    [Fact]
    public async Task StoredPasswordIsNotSentToAnotherBroker()
    {
        var store = new BrokenStore { Broken = false };
        store.Write("mqtt-password", "stored-secret");
        var dir = TempDir();
        await using var rig = await HostRig.StartAsync(web: true, tweak: s =>
        {
            s.DataDir = dir;
            s.Mqtt = SettingsLoader.Build([], null, dir).Mqtt;
        }, modules: new StoreModule(store));
        var result = await rig.App.Container.Resolve<ISettingsAccess>().TestMqttAsync(new Dictionary<string, string> { ["mqtt.host"] = "203.0.113.9" }, null);
        Assert.False(result.Ok);
        Assert.Contains("Enter the password", result.Message);
        Assert.DoesNotContain("stored-secret", result.Message);
    }

    /// <summary>
    /// Every answer carries the hardening headers; the Host header must name the loopback address while the listener is bound to it.
    /// </summary>
    [Fact]
    public async Task HeadersAndHostRule()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var health = await rig.Http.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("same-origin", health.Headers.GetValues("Referrer-Policy").Single());
        Assert.False(health.Headers.Contains("X-Frame-Options")); // embedding is allowed by default

        using var login = await rig.Http.GetAsync("/login");
        Assert.Equal("same-origin", login.Headers.GetValues("Referrer-Policy").Single());

        foreach (var host in new[] { "evil.example", "evil.example:80", "127.0.0.2" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/healthz");
            request.Headers.Host = host;
            using var response = await rig.Http.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        foreach (var host in new[] { "localhost", "localhost:1234", "127.0.0.1:99", "[::1]", "[::1]:8780" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/healthz");
            request.Headers.Host = host;
            using var response = await rig.Http.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    /// <summary>
    /// A listener open to the LAN answers every host name.
    /// </summary>
    [Theory]
    [InlineData("evil.example", false, true)]
    [InlineData("evil.example", true, false)]
    [InlineData("LOCALHOST:5", true, true)]
    public void HostRuleDependsOnTheBinding(string host, bool loopbackOnly, bool allowed) =>
        Assert.Equal(allowed, RequestHardening.HostAllowed(host, loopbackOnly));
}
