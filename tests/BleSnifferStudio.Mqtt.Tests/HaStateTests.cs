// The state message and the gate that keeps Home Assistant's database quiet.

using System.Text.Json.Nodes;
using Xunit;
using BleSnifferStudio.Mqtt.HomeAssistant;

namespace BleSnifferStudio.Mqtt.Tests;

public class HaStateTests
{
    private static JsonObject Build(JsonObject status, string pending = "") => HaState.Build(status, pending, "9.9.9");

    /// <summary>
    /// Single dongle: the keys of the plan with the values of the status.
    /// </summary>
    [Fact]
    public void SingleDongleStateHasThePlannedKeys()
    {
        var state = Build(HaRig.StatusOf());
        Assert.Equal("""{"connected":true,"mode":"ble","capturing":true,"recording":false,"recording_name":"","fps":5,"crc_errors":1,"following":"none","version":"9.9.9"}""", state.ToJsonString());
    }

    /// <summary>
    /// A followed device, a disconnected link and a recording show up; the recording name is the requested stem, never a path or timestamp.
    /// </summary>
    [Fact]
    public void FollowRecordingAndLinkAreReported()
    {
        var status = HaRig.StatusOf();
        status["link"] = "disconnected";
        status["follow"] = new JsonObject { ["addr"] = "11:22:33:44:55:66", ["connected"] = true };
        status["recording"] = new JsonObject { ["active"] = true, ["name"] = "take-1-20261223T101500123.pcapng", ["frames"] = 3, ["bytes"] = 100 };
        var state = Build(status, "ignored-while-recording");
        Assert.False(state["connected"]!.GetValue<bool>());
        Assert.Equal("11:22:33:44:55:66", state["following"]!.GetValue<string>());
        Assert.True(state["recording"]!.GetValue<bool>());
        Assert.Equal("take-1", state["recording_name"]!.GetValue<string>());
        status["recording"]!["name"] = "take-1-20261223T101500123-2.pcapng";
        Assert.Equal("take-1", Build(status)["recording_name"]!.GetValue<string>());
        status["recording"]!["name"] = "odd name.pcapng";
        Assert.Equal("", Build(status)["recording_name"]!.GetValue<string>()); // does not satisfy the text pattern: never published
    }

    /// <summary>
    /// While nothing is recorded the typed name is shown.
    /// </summary>
    [Fact]
    public void PendingNameIsShownWhileIdle() => Assert.Equal("next", Build(HaRig.StatusOf(), "next")["recording_name"]!.GetValue<string>());

    /// <summary>
    /// Several dongles: per dongle values, aggregate connection, no single mode or followed device.
    /// </summary>
    [Fact]
    public void MultiDongleStateHasPerDongleValues()
    {
        var status = HaRig.StatusOf(["d1", "d2"]);
        status["link"] = "partial";
        status["dongles"]![1]!["link"] = "disconnected";
        status["dongles"]![1]!["running"] = false;
        status["dongles"]![0]!["follow"] = new JsonObject { ["addr"] = "AA:BB:CC:DD:EE:FF", ["connected"] = false };
        var state = Build(status);
        Assert.False(state["connected"]!.GetValue<bool>());
        Assert.True(state["capturing"]!.GetValue<bool>()); // any dongle captures
        Assert.False(state.ContainsKey("mode"));
        Assert.False(state.ContainsKey("following"));
        Assert.Equal((true, 3L), (state["dongles"]!["d1"]!["connected"]!.GetValue<bool>(), state["dongles"]!["d1"]!["fps"]!.GetValue<long>()));
        Assert.False(state["dongles"]!["d2"]!["connected"]!.GetValue<bool>());
        Assert.False(state["dongles"]!["d2"]!["capturing"]!.GetValue<bool>());
        Assert.Equal("AA:BB:CC:DD:EE:FF", state["dongles"]!["d1"]!["following"]!.GetValue<string>());
    }

    // The gate with a manual clock; returns how many messages it let through.
    private static int Count(HaState gate, ManualClock clock, int seconds, Func<int, JsonObject> state)
    {
        var sent = 0;
        for (var second = 0; second < seconds; second++)
        {
            if (gate.Next(state(second), false) is not null)
            {
                sent++;
            }

            clock.Advance(TimeSpan.FromSeconds(1));
        }

        return sent;
    }

    /// <summary>
    /// A frame rate that changes every second produces one message per interval, not one per change (1000 changes in 60 s: at most 6).
    /// </summary>
    [Fact]
    public void ContinuousValuesAreLimitedToTheInterval()
    {
        var clock = new ManualClock();
        var gate = new HaState(clock, TimeSpan.FromSeconds(10));
        gate.Next(Build(HaRig.StatusOf()), true); // the announce
        var sent = 0;
        for (var i = 0; i < 1000; i++) // about 16 changes per simulated second
        {
            var status = HaRig.StatusOf();
            status["counters"]!["rx_rate_per_s"] = i;
            status["counters"]!["crc_bad"] = i / 3;
            sent += gate.Next(Build(status), false) is null ? 0 : 1;
            clock.Advance(TimeSpan.FromMilliseconds(60));
        }

        Assert.InRange(sent, 1, 5); // 60 s / 10 s, the announce is counted separately
    }

    /// <summary>
    /// An unchanged state is never sent again, however long it lasts.
    /// </summary>
    [Fact]
    public void UnchangedStateIsNotRepeated()
    {
        var clock = new ManualClock();
        var gate = new HaState(clock, TimeSpan.FromSeconds(5));
        gate.Next(Build(HaRig.StatusOf()), true);
        Assert.Equal(0, Count(gate, clock, 600, _ => Build(HaRig.StatusOf())));
    }

    /// <summary>
    /// A discrete change is sent at the next check after the one second gap; two changes inside the gap give one message, and
    /// the message repeats the old fast changing numbers.
    /// </summary>
    [Fact]
    public void DiscreteChangesWaitOnlyForTheGapAndKeepOldNumbers()
    {
        var clock = new ManualClock();
        var gate = new HaState(clock, TimeSpan.FromSeconds(10));
        gate.Next(Build(HaRig.StatusOf()), true);
        var changed = HaRig.StatusOf();
        changed["running"] = false;
        changed["counters"]!["rx_rate_per_s"] = 77;
        clock.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Null(gate.Next(Build(changed), false)); // inside the gap
        clock.Advance(TimeSpan.FromMilliseconds(700));
        var text = gate.Next(Build(changed), false);
        Assert.NotNull(text);
        var message = JsonNode.Parse(text)!;
        Assert.False(message["capturing"]!.GetValue<bool>());
        Assert.Equal(5, message["fps"]!.GetValue<int>()); // 77 waits for its interval
        Assert.Null(gate.Next(Build(changed), false));
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(77, JsonNode.Parse(gate.Next(Build(changed), false)!)!["fps"]!.GetValue<int>());
    }

    /// <summary>
    /// Flapping discrete values (a link that goes up and down every 100 ms) give at most one message per second.
    /// </summary>
    [Fact]
    public void FlappingIsLimitedToOnePerSecond()
    {
        var clock = new ManualClock();
        var gate = new HaState(clock, TimeSpan.FromSeconds(3600));
        gate.Next(Build(HaRig.StatusOf()), true);
        var sent = 0;
        for (var i = 0; i < 100; i++) // 10 s in 100 ms steps
        {
            var status = HaRig.StatusOf();
            status["link"] = i % 2 == 0 ? "disconnected" : "connected";
            sent += gate.Next(Build(status), false) is null ? 0 : 1;
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.InRange(sent, 1, 10);
    }

    /// <summary>
    /// A forced message ignores the gap (announce, birth, after a command).
    /// </summary>
    [Fact]
    public void ForceAlwaysSends()
    {
        var gate = new HaState(new ManualClock(), TimeSpan.FromSeconds(10));
        Assert.NotNull(gate.Next(Build(HaRig.StatusOf()), true));
        Assert.NotNull(gate.Next(Build(HaRig.StatusOf()), true));
    }
}
