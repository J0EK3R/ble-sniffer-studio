// Test rig: the whole headless application on a free loopback port with a simulated dongle.

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Host.Composition;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.Host.Tests;

/// <summary>
/// Starts a <see cref="StudioApp"/> (port 0, simulated dongle, temp record dir) and offers a small MCP client.
/// </summary>
public sealed class HostRig : IAsyncDisposable
{
    public const string Token = "test-token";

    private int _id;

    private HostRig(StudioApp app, SimulatedDongle dongle, string dir, HttpClient http)
    {
        App = app;
        Dongle = dongle;
        Dir = dir;
        Http = http;
    }

    public StudioApp App { get; }

    public SimulatedDongle Dongle { get; }

    public string Dir { get; }

    public HttpClient Http { get; }

    public static async Task<HostRig> StartAsync(bool noAuth = false, Action<Settings>? tweak = null, bool web = false,
        params Autofac.Module[] modules)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bss-host-" + Guid.NewGuid().ToString("N"));
        var settings = new Settings { McpToken = Token, NoAuth = noAuth };
        settings.Mcp.Port = 0;
        settings.Sniffer.RecordDir = dir;
        settings.Sniffer.Autostart = false;
        settings.Web.Enabled = web;
        settings.Web.RequireLogin = web; // the older web tests exercise the login; tests of the open mode switch it off in their tweak
        tweak?.Invoke(settings);
        var dongle = new SimulatedDongle();
        var app = new StudioApp(settings, new StudioOptions
        {
            Modules = [new SimulationModule(dongle), .. modules],
            RetryInitial = TimeSpan.FromMilliseconds(30), RetryMax = TimeSpan.FromMilliseconds(100),
        });
        await app.StartAsync();
        var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{app.Port}") };
        var rig = new HostRig(app, dongle, dir, http);
        if (!await TestSupport.Polling.UntilAsync(() => app.Engine.Settled))
        {
            throw new TimeoutException("engine did not settle");
        }

        return rig;
    }

    /// <summary>
    /// POSTs a JSON-RPC request with the token and returns the parsed response.
    /// </summary>
    public async Task<JsonNode> RpcAsync(string method, JsonObject? p = null)
    {
        using var request = Post(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++_id, ["method"] = method, ["params"] = p ?? new JsonObject() }.ToJsonString());
        using var response = await Http.SendAsync(request);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    /// <summary>
    /// Calls a tool and returns (payload, isError).
    /// </summary>
    public async Task<(JsonNode Payload, bool IsError)> CallAsync(string tool, JsonObject? args = null)
    {
        var reply = await RpcAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = args ?? new JsonObject() });
        var result = reply["result"]!;
        return (JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!, result["isError"]!.GetValue<bool>());
    }

    /// <summary>
    /// A POST /mcp request carrying the bearer token.
    /// </summary>
    public HttpRequestMessage Post(string body, string path = "/mcp", string? token = Token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    /// <summary>
    /// Reads a text file that another component may still hold open (the log file on Windows).
    /// </summary>
    public static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await App.DisposeAsync();
        if (Directory.Exists(Dir))
        {
            Directory.Delete(Dir, true);
        }
    }
}
