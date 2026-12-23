// Strict acceptance of commands from Home Assistant and their execution.

using BleSnifferStudio.Config;
using BleSnifferStudio.Mqtt.HomeAssistant;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public class HaCommandParserTests
{
    private static readonly HaIdentity Id = new(new MqttSettings { Id = "pc1", Prefix = "bs" }, "bs/pc1", ["d1", "d-2"]);

    private static MqttInbound Message(string topic, string payload, bool retain = false) => new(topic, System.Text.Encoding.UTF8.GetBytes(payload), retain, false);

    private static bool Accepts(string topic, string payload, bool retain = false) => HaCommandParser.TryParse(Message(topic, payload, retain), Id, out _, out _);

    /// <summary>
    /// The exact payloads of the entities are accepted on their own topics.
    /// </summary>
    [Fact]
    public void ExactCommandsAreAccepted()
    {
        Assert.True(HaCommandParser.TryParse(Message("bs/pc1/ha/capture/set", "ON"), Id, out var on, out _));
        Assert.Equal((HaCommandKind.Capture, true, (string?)null), (on!.Kind, on.On, on.Dongle));
        Assert.True(HaCommandParser.TryParse(Message("bs/pc1/ha/record/set", "OFF"), Id, out var off, out _));
        Assert.Equal((HaCommandKind.Record, false), (off!.Kind, off.On));
        Assert.True(HaCommandParser.TryParse(Message("bs/pc1/ha/d-2/capture/set", "OFF"), Id, out var dongle, out _));
        Assert.Equal("d-2", dongle!.Dongle);
        Assert.True(HaCommandParser.TryParse(Message("bs/pc1/ha/record_name/set", "take_1.a-b"), Id, out var name, out _));
        Assert.Equal("take_1.a-b", name!.Name);
        Assert.True(HaCommandParser.TryParse(Message("bs/pc1/ha/record_name/set", ""), Id, out var clear, out _));
        Assert.Equal("", clear!.Name);
    }

    /// <summary>
    /// Everything else is rejected: other case, whitespace, other words, unknown topics, unknown dongles.
    /// </summary>
    [Theory]
    [InlineData("bs/pc1/ha/capture/set", "on")]
    [InlineData("bs/pc1/ha/capture/set", "On")]
    [InlineData("bs/pc1/ha/capture/set", " ON")]
    [InlineData("bs/pc1/ha/capture/set", "ON ")]
    [InlineData("bs/pc1/ha/capture/set", "ON\n")]
    [InlineData("bs/pc1/ha/capture/set", "1")]
    [InlineData("bs/pc1/ha/capture/set", "TOGGLE")]
    [InlineData("bs/pc1/ha/capture/set", "")]
    [InlineData("bs/pc1/ha/capture/set", "{\"state\":\"ON\"}")]
    [InlineData("bs/pc1/ha/record/set", "true")]
    [InlineData("bs/pc1/ha/d9/capture/set", "ON")]
    [InlineData("bs/pc1/ha/capture/set/", "ON")]
    [InlineData("bs/pc1/ha/state", "ON")]
    [InlineData("other/pc1/ha/capture/set", "ON")]
    [InlineData("bs/pc1/ha/record_name/set", "../x")]
    [InlineData("bs/pc1/ha/record_name/set", "a/b")]
    [InlineData("bs/pc1/ha/record_name/set", "a\\b")]
    [InlineData("bs/pc1/ha/record_name/set", "C:\\x")]
    [InlineData("bs/pc1/ha/record_name/set", "..")]
    [InlineData("bs/pc1/ha/record_name/set", ".hidden")]
    [InlineData("bs/pc1/ha/record_name/set", "a b")]
    [InlineData("bs/pc1/ha/record_name/set", " x")]
    [InlineData("bs/pc1/ha/record_name/set", "x\n")]
    [InlineData("bs/pc1/ha/record_name/set", "a\0b")]
    [InlineData("bs/pc1/ha/record_name/set", "name-with-ä")]
    public void MalformedCommandsAreRejected(string topic, string payload) => Assert.False(Accepts(topic, payload));

    /// <summary>
    /// A name of 64 characters passes, 65 do not.
    /// </summary>
    [Fact]
    public void NameLengthLimit()
    {
        Assert.True(Accepts("bs/pc1/ha/record_name/set", new string('a', 64)));
        Assert.False(Accepts("bs/pc1/ha/record_name/set", new string('a', 65)));
    }

    /// <summary>
    /// A retained message is never a command, even a perfect one.
    /// </summary>
    [Fact]
    public void RetainedIsRejected()
    {
        Assert.False(Accepts("bs/pc1/ha/capture/set", "ON", retain: true));
        Assert.False(Accepts("bs/pc1/ha/record_name/set", "", retain: true)); // also the empty retained message that deletes a retained command
    }

    /// <summary>
    /// Oversize and invalid UTF-8 payloads are rejected.
    /// </summary>
    [Fact]
    public void OversizeAndInvalidUtf8AreRejected()
    {
        Assert.False(HaCommandParser.TryParse(new MqttInbound("bs/pc1/ha/capture/set", [], false, true), Id, out _, out _));
        Assert.False(HaCommandParser.TryParse(new MqttInbound("bs/pc1/ha/record_name/set", [0xC3, 0x28], false, false), Id, out _, out _));
        Assert.False(HaCommandParser.TryParse(new MqttInbound("bs/pc1/ha/record_name/set", new byte[81], false, false), Id, out _, out _));
    }

    // Executes a command with a fake control.
    private static async Task<(HaCommandResult Result, FakeHaControl Control, HaPendingName Pending)> Run(HaCommand command, Action<FakeHaControl>? script = null,
        string pending = "", TimeSpan? timeout = null)
    {
        var control = new FakeHaControl();
        script?.Invoke(control);
        var name = new HaPendingName();
        name.Set(pending);
        var executor = new HaCommandExecutor(control, name, timeout ?? TimeSpan.FromSeconds(5), new ManualClock(), NullLogger.Instance);
        return (await executor.ExecuteAsync(command, CancellationToken.None), control, name);
    }

    /// <summary>
    /// Capture commands call start / stop, with or without a dongle; the result says ok.
    /// </summary>
    [Fact]
    public async Task CaptureCommandsCallTheControl()
    {
        var (result, control, _) = await Run(new HaCommand(HaCommandKind.Capture, true, null, ""));
        Assert.Null(result.Error);
        Assert.Equal("""{"command":"capture","ok":true}""", result.ToJson());
        Assert.Equal(["start:"], control.Calls);
        (result, control, _) = await Run(new HaCommand(HaCommandKind.Capture, false, "d1", ""));
        Assert.Equal(["stop:d1"], control.Calls);
        Assert.Equal("""{"command":"capture","dongle":"d1","ok":true}""", result.ToJson());
    }

    /// <summary>
    /// A recording uses the typed name once, else an automatic ha- name from the clock; the typed name is forgotten afterwards.
    /// </summary>
    [Fact]
    public async Task RecordingNameIsUsedOnce()
    {
        var (_, control, pending) = await Run(new HaCommand(HaCommandKind.Record, true, null, ""), pending: "take-7");
        Assert.Equal(["record_start:take-7"], control.Calls);
        Assert.Equal("", pending.Value);
        (_, control, _) = await Run(new HaCommand(HaCommandKind.Record, true, null, ""));
        Assert.Matches(@"^record_start:ha-\d{8}-\d{6}$", control.Calls.Single());
        (_, control, _) = await Run(new HaCommand(HaCommandKind.Record, false, null, ""));
        Assert.Equal(["record_stop"], control.Calls);
    }

    /// <summary>
    /// The recording name command only stores the name; no engine call.
    /// </summary>
    [Fact]
    public async Task RecordNameOnlyStores()
    {
        var (result, control, pending) = await Run(new HaCommand(HaCommandKind.RecordName, false, null, "abc"));
        Assert.Equal("abc", pending.Value);
        Assert.Empty(control.Calls);
        Assert.Equal("""{"command":"record_name","ok":true}""", result.ToJson());
    }

    /// <summary>
    /// A refusal of the engine is reported with its text; an unexpected exception only as "internal error" (no details).
    /// </summary>
    [Fact]
    public async Task FailuresBecomeResults()
    {
        var (refused, _, _) = await Run(new HaCommand(HaCommandKind.Record, true, null, ""), c => c.Failure = new HaControlException("already recording to x.pcapng; stop it first"));
        Assert.Equal("""{"command":"record","ok":false,"error":"already recording to x.pcapng; stop it first"}""", refused.ToJson());
        var (broken, _, _) = await Run(new HaCommand(HaCommandKind.Capture, true, null, ""), c => c.Failure = new InvalidOperationException("secret detail C:\\Users\\x"));
        Assert.Equal("internal error", broken.Error);
    }

    /// <summary>
    /// A call that never returns (and ignores its token) is reported as timed out; the executor is free again.
    /// </summary>
    [Fact]
    public async Task HangingCallTimesOut()
    {
        var (result, _, _) = await Run(new HaCommand(HaCommandKind.Capture, true, null, ""), c => c.Gate = new TaskCompletionSource(), timeout: TimeSpan.FromMilliseconds(100));
        Assert.StartsWith("timed out", result.Error);
    }
}
