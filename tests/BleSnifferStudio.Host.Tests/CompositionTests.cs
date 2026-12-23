// Composition of the application: the one Autofac container resolves everything, the singletons are really shared
// between web server, MCP, MQTT and UI, and the shutdown disposes each component exactly once in the documented order.

using Autofac;
using Autofac.Core;
using BleSnifferStudio.Cli;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Host.Composition;
using BleSnifferStudio.Mcp;
using BleSnifferStudio.Mqtt;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class CompositionTests
{
    // Settings of a Mqtt client that cannot even be set up (no broker needed), as in ShutdownTests.
    private static void MqttOn(Config.Settings s)
    {
        s.Mqtt.Enabled = true;
        s.Mqtt.Host = "127.0.0.1";
        s.Mqtt.Port = 1;
        s.Mqtt.Tls = true;
        s.Mqtt.Cafile = Path.Combine(Path.GetTempPath(), "bss-no-such-ca-" + Guid.NewGuid().ToString("N") + ".pem");
    }

    /// <summary>
    /// A component the container owns and counts the disposals of.
    /// </summary>
    private sealed class Counted : IDisposable
    {
        public int Disposed;

        public void Dispose() => Interlocked.Increment(ref Disposed);
    }

    /// <summary>
    /// Adds probe steps around the real ones and a component the container owns.
    /// </summary>
    private sealed class ProbeModule(List<string> events, Counted counted, Func<bool> dongleRunning, bool failing) : Module
    {
        protected override void Load(ContainerBuilder builder)
        {
            builder.RegisterInstance(counted).AsSelf(); // owned by the container: it disposes it at the end
            Step(builder, "before-web", ShutdownOrder.Web - 50, false);
            Step(builder, "between-web-and-mqtt", ShutdownOrder.Web + 50, failing); // this one throws
            Step(builder, "between-mqtt-and-engine", ShutdownOrder.Mqtt + 50, false);
            Step(builder, "after-engine", ShutdownOrder.Engine + 50, false);
        }

        private void Step(ContainerBuilder builder, string name, int order, bool fail) =>
            builder.RegisterInstance(new ShutdownStep(name, order, () =>
            {
                events.Add($"{name}:{(dongleRunning() ? "running" : "stopped")}");
                return fail ? throw new InvalidOperationException("probe failure") : ValueTask.CompletedTask;
            })).AsSelf();
    }

    /// <summary>
    /// Every registered service of the CLI-like composition (MCP, MQTT, web UI on) can be resolved.
    /// </summary>
    [Fact]
    public async Task ContainerResolvesEveryRegistration()
    {
        await using var rig = await HostRig.StartAsync(web: true, tweak: MqttOn, modules: new CliModule());
        var container = rig.App.Container;
        var services = container.ComponentRegistry.Registrations.SelectMany(r => r.Services).OfType<TypedService>()
            .Select(s => s.ServiceType).Where(t => !t.IsGenericTypeDefinition && t != typeof(IStartable)).Distinct().ToList();
        Assert.Contains(typeof(SnifferEngine), services);
        Assert.Contains(typeof(MqttHost), services);
        Assert.Contains(typeof(McpDispatcher), services);
        Assert.Contains(typeof(WebServer), services);
        foreach (var service in services)
        {
            Assert.NotNull(container.Resolve(service));
        }

        Assert.True(container.IsRegistered<ConsoleLogging>()); // the CLI platform module took effect
    }

    /// <summary>
    /// Without MCP and MQTT the optional components are simply not registered.
    /// </summary>
    [Fact]
    public async Task DisabledAreasAreNotRegistered()
    {
        await using var rig = await HostRig.StartAsync(tweak: s => s.Mcp.Enabled = false);
        Assert.False(rig.App.Container.IsRegistered<McpDispatcher>());
        Assert.False(rig.App.Container.IsRegistered<WebServer>());
        Assert.Null(rig.App.Container.Resolve<MqttHost>().Current); // MQTT is off: no publisher (it can be switched on later)
        Assert.False(rig.App.Container.IsRegistered<ConsoleLogging>());
        Assert.Equal(0, rig.App.Port);
        Assert.NotNull(rig.App.Context); // the desktop shell still shows the UI in-process
    }

    /// <summary>
    /// Engine, activity feed, MQTT publisher and UI context are single instances seen identically by the container,
    /// MCP, the web server's service provider and the desktop window's scope.
    /// </summary>
    [Fact]
    public async Task SingleInstancesAreSharedBetweenWebMcpMqttAndUi()
    {
        await using var rig = await HostRig.StartAsync(web: true, tweak: MqttOn, modules: new FakeDesktopModule());
        var app = rig.App;
        var container = app.Container;
        var web = container.Resolve<WebServer>().Services!;
        var desktop = app.CreateDesktopServices(s => s.AddSingleton<Marker>());
        var host = container.Resolve<MqttHost>();
        var mqtt = host.Current!;

        Assert.Same(app.Engine, container.Resolve<ISnifferEngine>());
        Assert.Same(app.Engine, web.GetRequiredService<SnifferEngine>());
        Assert.Same(app.Engine, desktop.GetRequiredService<SnifferEngine>());
        Assert.Same(app.Engine, container.Resolve<ToolContext>().Engine);
        Assert.Same(app.Engine, app.Context.Engine);
        Assert.Same(host, web.GetRequiredService<MqttHost>());
        Assert.Same(mqtt, web.GetRequiredService<MqttHost>().Current);
        Assert.Same(host, app.Context.MqttStatus!.Target); // the status the UI shows is the one of the MQTT host
        Assert.Same(host, container.Resolve<ToolContext>().MqttStatus!.Target); // and the one MCP reports
        Assert.Same(app.Context, web.GetRequiredService<StudioContext>());
        Assert.Same(app.Context.Activity, desktop.GetRequiredService<StudioContext>().Activity);
        Assert.Same(container.Resolve<McpDispatcher>(), web.GetRequiredService<McpDispatcher>());
        Assert.Same(web.GetRequiredService<ActivityLog>(), container.Resolve<ActivityLog>());
        Assert.NotNull(desktop.GetService<Marker>()); // the framework services of the window live in the same scope
    }

    /// <summary>
    /// The desktop window gets the same engine and feed but needs no login and may open files; the browser's context is
    /// unchanged.
    /// </summary>
    [Fact]
    public async Task DesktopContextSkipsLoginAndOffersFiles()
    {
        await using var rig = await HostRig.StartAsync(web: true, modules: new FakeDesktopModule());
        var window = rig.App.CreateDesktopServices(_ => { }).GetRequiredService<StudioContext>();
        Assert.False(window.Info.AuthRequired);
        Assert.IsType<FakeFiles>(window.Files);
        Assert.True(rig.App.Context.Info.AuthRequired);
        Assert.Null(rig.App.Context.Files);
        Assert.Same(rig.App.Context.Engine, window.Engine);
    }

    /// <summary>
    /// The shutdown steps run in the documented order (web, MQTT, engine) around the probes, a failing step does not
    /// skip the others, the dongle is stopped by the engine step, and a second stop or dispose does nothing.
    /// </summary>
    [Fact]
    public async Task ShutdownRunsEveryStepOnceInOrderEvenWhenOneFails()
    {
        var events = new List<string>();
        var counted = new Counted();
        Simulation.SimulatedDongle? dongle = null; // set once the rig exists; the probes read it while shutting down
        await using var rig = await HostRig.StartAsync(web: true, tweak: MqttOn,
            modules: new ProbeModule(events, counted, () => dongle?.Running ?? true, failing: true));
        dongle = rig.Dongle;
        await rig.App.Engine.StartAsync();
        Assert.True(rig.Dongle.Running);
        var stopsBefore = rig.Dongle.Sent.Count(c => c == "stop");

        await rig.App.StopAsync();
        await rig.App.StopAsync(); // idempotent
        await rig.App.DisposeAsync();

        Assert.Equal(["before-web:running", "between-web-and-mqtt:running", "between-mqtt-and-engine:running", "after-engine:stopped"], events);
        Assert.Equal("stop", rig.Dongle.Sent[^1]);
        Assert.Equal(stopsBefore + 1, rig.Dongle.Sent.Count(c => c == "stop")); // one stop from the one engine disposal
        Assert.Equal(1, counted.Disposed); // the container disposed its own component once
    }

    /// <summary>
    /// The components that have an ordered shutdown step are externally owned (the container never disposes them), and
    /// each has exactly one step; everything else is owned by the container.
    /// </summary>
    [Fact]
    public async Task OrderedComponentsAreExternallyOwnedAndHaveOneStep()
    {
        await using var rig = await HostRig.StartAsync(web: true, tweak: MqttOn);
        var registry = rig.App.Container.ComponentRegistry;
        foreach (var type in new[] { typeof(SnifferEngine), typeof(MqttHost), typeof(WebServer) })
        {
            var registration = registry.Registrations.Single(r => r.Services.OfType<TypedService>().Any(s => s.ServiceType == type));
            Assert.Equal(InstanceOwnership.ExternallyOwned, registration.Ownership);
        }

        var steps = rig.App.Container.Resolve<IEnumerable<ShutdownStep>>().OrderBy(s => s.Order).Select(s => s.Name).ToArray();
        Assert.Equal(["web server", "MQTT", "engine"], steps);
    }

    /// <summary>
    /// A component that fails while the constructor resolves it: the container and the ordered components created so far
    /// are disposed before the exception reaches the caller.
    /// </summary>
    [Fact]
    public void FailingConstructorDisposesTheContainer()
    {
        var counted = new Counted();
        var ran = new List<string>();
        var module = new FailingModule(counted, ran);
        var settings = new Config.Settings { McpToken = "t", NoAuth = false };
        settings.Mcp.Port = 0;
        var error = Assert.ThrowsAny<Exception>(() => new StudioApp(settings, new StudioOptions { Modules = [module] })); // Autofac wraps the cause
        Assert.Contains("broken component", error.ToString());
        Assert.Equal(1, counted.Disposed); // container disposed
        Assert.Contains("engine", ran); // and the engine that was already created got its shutdown step
    }

    /// <summary>
    /// After the stop the port reads 0 instead of throwing from the disposed container.
    /// </summary>
    [Fact]
    public async Task PortIsReadableAfterStop()
    {
        await using var rig = await HostRig.StartAsync();
        Assert.NotEqual(0, rig.App.Port);
        await rig.App.StopAsync();
        Assert.Equal(0, rig.App.Port);
    }

    private sealed class FailingModule(Counted counted, List<string> ran) : Module
    {
        protected override void Load(ContainerBuilder builder)
        {
            builder.RegisterInstance(counted).AsSelf();
            builder.RegisterInstance(new ShutdownStep("probe", ShutdownOrder.Engine + 1, () =>
            {
                ran.Add("engine"); // runs after the engine step: the engine existed and was disposed before it
                return ValueTask.CompletedTask;
            })).AsSelf();
            builder.Register<McpDispatcher>(_ => throw new InvalidOperationException("broken component")).SingleInstance();
        }
    }

    /// <summary>
    /// The CLI composition: a simulated run has the console logging module and the simulated dongle in the container.
    /// </summary>
    [Fact]
    public async Task CliRunUsesItsPlatformModules()
    {
        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource<StudioApp>();
        var env = new Dictionary<string, string> { ["BLE_SNIFFER_MCP_TOKEN"] = "tok" };
        var recordDir = Path.Combine(Path.GetTempPath(), "bss-comp-" + Guid.NewGuid().ToString("N"));
        var run = CliRunner.RunAsync(["--simulate", "--mcp-port=0", "--record-dir", recordDir], env, new StringWriter(), new StringWriter(), stop.Token,
            app => ready.TrySetResult(app));
        try
        {
            var app = await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.True(app.Container.IsRegistered<ConsoleLogging>());
            Assert.IsType<Simulation.SimulatedDongle>(app.Container.Resolve<Link.ISerialOpener>());
        }
        finally
        {
            stop.Cancel();
        }

        Assert.Equal(0, await run);
        if (Directory.Exists(recordDir))
        {
            Directory.Delete(recordDir, true);
        }
    }

    private sealed class Marker;

    private sealed class FakeFiles : IFileActions
    {
        public void ShowInFolder(string path)
        {
        }
    }

    /// <summary>
    /// Stands in for the Windows module (which cannot be loaded on Linux): it contributes the file actions.
    /// </summary>
    private sealed class FakeDesktopModule : Module
    {
        protected override void Load(ContainerBuilder builder) => builder.RegisterType<FakeFiles>().As<IFileActions>().SingleInstance();
    }
}
