// HTTP edge cases of the MCP endpoint: auth, origin guard, verbs, size limits, keep-alive.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class HttpEdgeTests
{
    private const string Ping = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";

    [Fact]
    public async Task HealthzNeedsNoToken()
    {
        await using var rig = await HostRig.StartAsync();
        using var response = await rig.Http.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("{\"ok\":true}", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task MissingOrWrongTokenIs401(string? token)
    {
        await using var rig = await HostRig.StartAsync();
        using var response = await rig.Http.SendAsync(rig.Post(Ping, token: token));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        Assert.Equal("{\"error\":\"unauthorized\"}", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NoAuthModeAcceptsRequestsWithoutToken()
    {
        await using var rig = await HostRig.StartAsync(noAuth: true);
        using var response = await rig.Http.SendAsync(rig.Post(Ping, token: null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ForeignOriginIs403BeforeAuth()
    {
        await using var rig = await HostRig.StartAsync();
        using var evil = rig.Post(Ping, token: null);
        evil.Headers.Add("Origin", "http://evil.example");
        using var response = await rig.Http.SendAsync(evil);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var same = rig.Post(Ping);
        same.Headers.Add("Origin", $"http://127.0.0.1:{rig.App.Port}");
        using var ok = await rig.Http.SendAsync(same);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task VerbsAndPathsFollowTheContract()
    {
        await using var rig = await HostRig.StartAsync();
        using var get = await rig.Http.GetAsync("/mcp");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, get.StatusCode);
        Assert.Equal("POST", get.Content.Headers.Allow.Single());
        using var delete = await rig.Http.DeleteAsync("/mcp");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, delete.StatusCode);
        using var other = await rig.Http.GetAsync("/nothing");
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        using var post = await rig.Http.SendAsync(rig.Post(Ping, "/other"));
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }

    [Fact]
    public async Task OversizedBodyIs413AndServerStaysUsable()
    {
        await using var rig = await HostRig.StartAsync();
        using var response = await rig.Http.SendAsync(rig.Post(new string(' ', McpHttp.BodyLimit + 1000)));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        using var after = await rig.Http.SendAsync(rig.Post(Ping));
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task NotificationsAnswer202AndBadJsonIs400()
    {
        await using var rig = await HostRig.StartAsync();
        using var notification = await rig.Http.SendAsync(rig.Post("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));
        Assert.Equal(HttpStatusCode.Accepted, notification.StatusCode);
        using var bad = await rig.Http.SendAsync(rig.Post("{nope"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task InvalidContentLengthIs400()
    {
        await using var rig = await HostRig.StartAsync();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, rig.App.Port);
        var stream = client.GetStream();
        var request = $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1\r\nAuthorization: Bearer {HostRig.Token}\r\nContent-Length: abc\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        var buffer = new byte[256];
        var read = await stream.ReadAsync(buffer);
        Assert.StartsWith("HTTP/1.1 400", Encoding.ASCII.GetString(buffer, 0, read));
    }

    [Fact]
    public async Task KeepAliveConnectionServesManyRequests()
    {
        await using var rig = await HostRig.StartAsync();
        for (var i = 0; i < 20; i++)
        {
            using var response = await rig.Http.SendAsync(rig.Post(Ping));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }
}
