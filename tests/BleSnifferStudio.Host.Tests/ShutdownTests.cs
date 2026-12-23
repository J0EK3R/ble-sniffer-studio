// Shutdown of the application: it must not deadlock on a UI thread and one failing component must not keep the
// engine from stopping the dongle.

using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class ShutdownTests
{
    /// <summary>
    /// A synchronisation context that only queues work: like a UI thread that is blocked in the exit handler.
    /// </summary>
    private sealed class BlockedContext : SynchronizationContext
    {
        public int Posted;

        public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref Posted);
    }

    /// <summary>
    /// Blocking shutdown from a thread whose context never runs posted work (the WPF exit handler) completes.
    /// </summary>
    [Fact]
    public async Task BlockingStopDoesNotNeedTheCallersContext()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        await rig.App.Engine.StartAsync();
        var context = new BlockedContext();
        var finished = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                rig.App.StopBlocking();
                finished.SetResult();
            }
            catch (Exception ex)
            {
                finished.SetException(ex);
            }
        });
        thread.Start();
        // a deadlock would never finish; the generous limit only turns a hang into a failure
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.False(rig.Dongle.Running);
    }

    /// <summary>
    /// A broken MQTT client setup (unreadable CA file) neither kills MQTT silently nor aborts the shutdown: the dongle
    /// still gets its stop command and the call does not throw.
    /// </summary>
    [Fact]
    public async Task FailingMqttSetupStillStopsTheDongle()
    {
        await using var rig = await HostRig.StartAsync(tweak: s =>
        {
            s.Mqtt.Enabled = true;
            s.Mqtt.Host = "127.0.0.1";
            s.Mqtt.Port = 1; // never reached: the client cannot even be set up
            s.Mqtt.Tls = true;
            s.Mqtt.Cafile = Path.Combine(Path.GetTempPath(), "bss-no-such-ca-" + Guid.NewGuid().ToString("N") + ".pem");
        });
        await rig.App.Engine.StartAsync();
        Assert.True(rig.Dongle.Running);
        Assert.True(await Polling.UntilAsync(() => rig.App.Context.MqttStatus!()!["connect_failures"]!.Num() >= 1));
        Assert.Contains("cannot set up", rig.App.Context.MqttStatus!()!["last_error"]!.GetValue<string>());

        await rig.App.StopAsync(); // must not throw
        Assert.False(rig.Dongle.Running);
        Assert.Equal("stop", rig.Dongle.Sent[^1]);
    }
}
