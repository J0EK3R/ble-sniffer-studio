// Tests of the command line: parsing, exit codes and a real run with the simulated dongle.

using BleSnifferStudio.Cli;
using BleSnifferStudio.TestSupport;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class CliTests
{
    // No token in the environment; the data directory is a throw-away one so a test never touches the real profile.
    private static readonly Dictionary<string, string> NoEnv = new() { ["XDG_CONFIG_HOME"] = Directory.CreateTempSubdirectory("bss-cli-cfg-").FullName };

    private static async Task<(int Code, string Out, string Err)> Run(string[] args, Dictionary<string, string>? env = null, CancellationToken stop = default,
        Action<StudioApp>? started = null)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var code = await CliRunner.RunAsync(args, env ?? NoEnv, stdout, stderr, stop, started);
        return (code, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public async Task VersionAndHelpExitZero()
    {
        var (code, output, _) = await Run(["--version"]);
        Assert.Equal(0, code);
        Assert.Equal($"ble-sniffer-studio {StudioInfo.Version}", output.Trim());
        var (helpCode, help, _) = await Run(["-h"]);
        Assert.Equal(0, helpCode);
        Assert.Contains("--simulate", help);
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("--mcp-port=abc")]
    [InlineData("--log-level=LOUD")]
    [InlineData("--port")]
    [InlineData("--no-mcp=1")]
    public async Task UsageErrorsExitTwo(string arg)
    {
        var (code, _, err) = await Run([arg]);
        Assert.Equal(2, code);
        Assert.Contains("error:", err);
    }

    /// <summary>
    /// <c>--require-login</c> forces the web login on for the run and marks it as forced; without it nothing changes.
    /// </summary>
    [Fact]
    public async Task RequireLoginFlagForcesTheLoginOn()
    {
        var plain = new BleSnifferStudio.Config.Settings();
        CliOptions.Parse([]).Apply(plain);
        Assert.False(plain.Web.RequireLogin);
        var forced = new BleSnifferStudio.Config.Settings();
        CliOptions.Parse(["--require-login"]).Apply(forced);
        Assert.True(forced.Web.RequireLogin);
        Assert.True(forced.RequireLoginForced);
        Assert.Contains("--require-login", CliOptions.Usage);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ListPortsExitsZero() => Assert.Equal(0, (await Run(["--list-ports"])).Code);

    [Fact]
    public async Task StartWithoutTokenCreatesAndReusesTheStoredToken()
    {
        var tokenFile = Path.Combine(NoEnv["XDG_CONFIG_HOME"], "ble-sniffer-studio", "mcp-token.txt");
        var tokens = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            using var stop = new CancellationTokenSource();
            var recordDir = Path.Combine(Path.GetTempPath(), "bss-cli-" + Guid.NewGuid().ToString("N"));
            var run = Run(["--simulate", "--mcp-port=0", "--record-dir", recordDir], null, stop.Token, _ => stop.Cancel());
            Assert.Equal(0, (await run).Code);
            tokens.Add(File.ReadAllText(tokenFile).Trim());
        }

        Assert.Equal(tokens[0], tokens[1]); // created once, reused by the second start
    }

    [Fact]
    public async Task InitTokenCreatesFileOnceAndNeverOverwrites()
    {
        var path = Path.Combine(Path.GetTempPath(), "bss-token-" + Guid.NewGuid().ToString("N"), "mcp.token");
        try
        {
            var (code, _, _) = await Run(["--init-token", path]);
            Assert.Equal(0, code);
            var token = (await File.ReadAllTextAsync(path)).Trim();
            Assert.Equal(64, token.Length);
            var (again, _, err) = await Run(["--init-token", path]);
            Assert.Equal(2, again);
            Assert.Contains("already exists", err);
            Assert.Equal(token, (await File.ReadAllTextAsync(path)).Trim());
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public async Task BusyPortExitsThree()
    {
        var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        try
        {
            var port = ((IPEndPoint)blocker.LocalEndpoint).Port;
            var (code, _, err) = await Run(["--simulate", "--no-auth", $"--mcp-port={port}"]);
            Assert.Equal(3, code);
            Assert.Contains("cannot bind", err);
        }
        finally
        {
            blocker.Stop();
        }
    }

    [Fact]
    public async Task SimulatedRunServesMcpUntilStopped()
    {
        using var stop = new CancellationTokenSource();
        var env = new Dictionary<string, string> { ["BLE_SNIFFER_MCP_TOKEN"] = "tok" };
        var recordDir = Path.Combine(Path.GetTempPath(), "bss-cli-" + Guid.NewGuid().ToString("N"));
        var ready = new TaskCompletionSource<StudioApp>();
        var run = Run(["--simulate", "--mcp-port=0", "--record-dir", recordDir], env, stop.Token, app => ready.TrySetResult(app));
        try
        {
            var app = await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{app.Port}") };
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/healthz")).StatusCode);
            Assert.True(await Polling.UntilAsync(() => app.Engine.LastSeq > 0)); // simulated traffic arrives
        }
        finally
        {
            stop.Cancel();
        }

        var (code, _, _) = await run;
        Assert.Equal(0, code);
        if (Directory.Exists(recordDir))
        {
            Directory.Delete(recordDir, true);
        }
    }
}
