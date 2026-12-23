// MQTT from the settings page: live apply against an in-process broker, the password and the connection test.

using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI;
using MQTTnet.Server;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public sealed class MqttSettingsTests : IAsyncLifetime
{
    private readonly ConcurrentQueue<(string Topic, string Payload)> _seen = new();
    private readonly ConcurrentQueue<string> _logins = new();
    private MqttServer _broker = null!;
    private int _port;
    private string _requiredPassword = "";

    public async ValueTask InitializeAsync()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _broker = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint()
            .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).WithDefaultEndpointPort(_port).Build());
        _broker.InterceptingPublishAsync += e =>
        {
            _seen.Enqueue((e.ApplicationMessage.Topic, Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray())));
            return Task.CompletedTask;
        };
        _broker.ValidatingConnectionAsync += e =>
        {
            if (_requiredPassword.Length > 0 && (e.UserName != "bob" || e.Password != _requiredPassword))
            {
                e.ReasonCode = MQTTnet.Protocol.MqttConnectReasonCode.BadUserNameOrPassword;
            }

            return Task.CompletedTask;
        };
        await _broker.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _broker.StopAsync();
        _broker.Dispose();
    }

    // Default MQTT settings with the normalisations of the loader (port, id, client id).
    private static MqttSettings Normalised(string dir) => SettingsLoader.Build([], null, dir).Mqtt;

    private static string TempDir() => Directory.CreateTempSubdirectory("bss-mqtt-").FullName;

    private static Dictionary<string, string> Values(params (string Id, string Value)[] pairs) => pairs.ToDictionary(p => p.Id, p => p.Value);

    private bool Seen(string topic, string payload) => _seen.Any(m => m.Topic == topic && m.Payload == payload);

    /// <summary>
    /// MQTT is switched on, re-pointed and switched off from the settings without a restart: each replaced publisher
    /// publishes offline, the new one comes online, the status follows.
    /// </summary>
    [Fact]
    public async Task MqttChangesApplyWithoutARestart()
    {
        var dir = TempDir();
        await using var rig = await HostRig.StartAsync(web: true, tweak: s =>
        {
            s.DataDir = dir;
            s.Mqtt = Normalised(dir); // as the loader leaves it: nothing is "overridden", so the page may change it
        });
        var service = rig.App.Container.Resolve<ISettingsAccess>();
        var host = rig.App.Container.Resolve<MqttHost>();
        Assert.Null(host.Current);
        Assert.Contains("\"enabled\":false", (await rig.CallAsync("status")).Payload["mqtt"]!.ToJsonString());

        var on = await service.SaveAsync(Values(("mqtt.enabled", "true"), ("mqtt.host", "127.0.0.1"), ("mqtt.port", _port.ToString()), ("mqtt.prefix", "two"), ("mqtt.id", "live")), false);
        Assert.True(on.Ok, on.Message);
        Assert.Empty(on.Restart);
        Assert.True(await Polling.UntilAsync(() => Seen("two/live/availability", "online")));
        // "online" is published before the publisher marks itself connected, so wait for the state instead of reading it once
        Assert.True(await Polling.UntilAsync(() => host.Status()?["connected"]?.GetValue<bool>() == true));
        Assert.True((await rig.CallAsync("status")).Payload["mqtt"]!["connected"]!.GetValue<bool>()); // MCP follows the new publisher

        var moved = await service.SaveAsync(Values(("mqtt.prefix", "three")), false);
        Assert.True(moved.Ok, moved.Message);
        Assert.True(await Polling.UntilAsync(() => Seen("two/live/availability", "offline"))); // the old publisher said goodbye
        Assert.True(await Polling.UntilAsync(() => Seen("three/live/availability", "online")));

        var off = await service.SaveAsync(Values(("mqtt.enabled", "false")), false);
        Assert.True(off.Ok, off.Message);
        Assert.True(await Polling.UntilAsync(() => Seen("three/live/availability", "offline")));
        Assert.Null(host.Current);
        Assert.Null(rig.App.Context.MqttStatus!());
    }

    /// <summary>
    /// The password is stored protected, applied at once and appears nowhere: not in the config file, the status, the logs or
    /// what the page can read; the connection test uses a typed or the stored one and does not echo it.
    /// </summary>
    [Fact]
    public async Task PasswordIsStoredAppliedAndNeverLeaks()
    {
        const string password = "Pa55-secret-value";
        _requiredPassword = password;
        var dir = TempDir();
        var logFile = Path.Combine(dir, "app.log");
        var rig = await HostRig.StartAsync(web: true, tweak: s =>
        {
            s.DataDir = dir;
            s.Log.File = logFile;
            s.Mqtt = Normalised(dir);
        });
        var service = rig.App.Container.Resolve<ISettingsAccess>();
        var form = Values(("mqtt.host", "127.0.0.1"), ("mqtt.port", _port.ToString()), ("mqtt.username", "bob"));

        // no password yet: the broker refuses, the test says why
        var refused = await service.TestMqttAsync(form, null);
        Assert.False(refused.Ok);
        Assert.False(service.MqttPassword().Stored);
        await Task.Delay(2100); // the test is rate limited to one per two seconds
        var wrongTyped = await service.TestMqttAsync(form, "wrong-password");
        Assert.False(wrongTyped.Ok);
        Assert.DoesNotContain("wrong-password", wrongTyped.Message);
        var tooFast = await service.TestMqttAsync(form, password);
        Assert.Contains("Wait a moment", tooFast.Message);
        await Task.Delay(2100);
        var typed = await service.TestMqttAsync(form, password); // nothing saved, the typed one works
        Assert.True(typed.Ok, typed.Message);
        Assert.DoesNotContain(password, typed.Message);

        // save the settings and the password: MQTT connects at once
        Assert.True((await service.SaveAsync(Values(("mqtt.enabled", "true"), ("mqtt.host", "127.0.0.1"), ("mqtt.port", _port.ToString()), ("mqtt.username", "bob"),
            ("mqtt.prefix", "pw"), ("mqtt.id", "pw")), false)).Ok);
        Assert.False(Seen("pw/pw/availability", "online")); // the broker keeps refusing without the password
        var stored = await service.SetMqttPasswordAsync(password, false);
        Assert.True(stored.Ok, stored.Message);
        Assert.True(await Polling.UntilAsync(() => Seen("pw/pw/availability", "online")));
        Assert.Equal(new MqttPasswordView(false, true), service.MqttPassword());

        // the secret is in the secret store only
        var secretFile = Directory.GetFiles(Path.Combine(dir, "secrets")).Single();
        Assert.Equal(password, rig.App.Container.Resolve<ISecretStore>().Read(Path.GetFileNameWithoutExtension(secretFile)));
        if (OperatingSystem.IsWindows())
        {
            // a DPAPI blob: the plain password is in the file neither as UTF-8 nor as UTF-16
            var raw = File.ReadAllBytes(secretFile);
            Assert.False(raw.AsSpan().IndexOf(Encoding.UTF8.GetBytes(password)) >= 0);
            Assert.False(raw.AsSpan().IndexOf(Encoding.Unicode.GetBytes(password)) >= 0);
        }
        else
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(secretFile));
        }

        var status = (await rig.CallAsync("status")).Payload.ToJsonString();
        var view = string.Join("\n", service.View().Fields.Select(f => f.Value));
        var activity = string.Join("\n", rig.App.Container.Resolve<ActivityLog>().Lines());
        var config = File.ReadAllText(Path.Combine(dir, "config.toml"));
        var context = rig.App.Context.MqttStatus!()!.ToJsonString();
        await service.SetMqttPasswordAsync(null, true);
        Assert.False(service.MqttPassword().Stored);
        Assert.Empty(Directory.GetFiles(Path.Combine(dir, "secrets")));
        await rig.DisposeAsync();
        var file = HostRig.ReadShared(logFile);
        foreach (var text in new[] { status, view, activity, config, context, file })
        {
            Assert.DoesNotContain(password, text);
            Assert.DoesNotContain("wrong-password", text);
        }
    }

    /// <summary>
    /// A password from the environment wins, is reported as such and cannot be changed in the UI.
    /// </summary>
    [Fact]
    public async Task EnvironmentPasswordCannotBeChangedInTheUi()
    {
        await using var rig = await HostRig.StartAsync(tweak: s =>
        {
            s.DataDir = TempDir();
            s.Mqtt.Password = "from-env";
            s.MqttPasswordFromEnvironment = true;
        });
        var service = rig.App.Container.Resolve<ISettingsAccess>();
        Assert.Equal(new MqttPasswordView(true, false), service.MqttPassword());
        var attempt = await service.SetMqttPasswordAsync("other", false);
        Assert.False(attempt.Ok);
        Assert.Contains("BLE_SNIFFER_MQTT_PASSWORD", attempt.Message);
        Assert.DoesNotContain("from-env", attempt.Message);
    }

    /// <summary>
    /// The page cannot be misused to change MQTT without a session: the settings and test live behind the same guard
    /// as every page and there is no HTTP endpoint for them (they are circuit calls).
    /// </summary>
    [Fact]
    public async Task SettingsHaveNoPlainHttpEndpoint()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = rig.Http.BaseAddress };
        foreach (var path in new[] { "/settings", "/settings/save", "/settings/mqtt/test" })
        {
            using var get = await http.GetAsync(path);
            Assert.Equal(HttpStatusCode.Redirect, get.StatusCode); // without a session: to the login
            using var post = await http.PostAsync(path, new FormUrlEncodedContent([new("mqtt.host", "x")]));
            Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        }
    }
}
