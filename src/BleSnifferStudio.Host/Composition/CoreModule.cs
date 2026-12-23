// Autofac module of the core services: settings, logging, activity feed and the capture engine.

using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using BleSnifferStudio.UI;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Marker a platform module registers when log lines shall also go to the console (stderr); the CLI does, the
/// desktop window and the tests do not.
/// </summary>
public sealed class ConsoleLogging;

/// <summary>
/// Registers settings, logging, the activity feed, the default serial access and the single <see cref="SnifferEngine"/> (which drives one or several dongles).
/// Platform modules registered later replace <see cref="ISerialOpener"/> and <see cref="IPortEnumerator"/>.
/// </summary>
/// <param name="settings">Effective settings.</param>
/// <param name="options">Replaceable values of the application.</param>
public sealed class CoreModule(Settings settings, StudioOptions options) : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterInstance(settings).AsSelf();
        builder.RegisterInstance(options).AsSelf();
        builder.RegisterType<ActivityLog>().AsSelf().SingleInstance();

        // disposed by the container as its very last act: the shutdown steps still log
        builder.Register(c => LoggingFactory.Create(settings, c.IsRegistered<ConsoleLogging>(), c.Resolve<ActivityLog>()))
            .As<ILoggerFactory>().SingleInstance();

        // defaults: the real hardware; the instances are shared resources, not owned by the container
        builder.RegisterInstance(new SerialPortOpener()).As<ISerialOpener>().ExternallyOwned();
        builder.RegisterInstance(new SystemPortEnumerator()).As<IPortEnumerator>().ExternallyOwned();

        builder.RegisterType<PortClaims>().AsSelf().SingleInstance();
        builder.Register(c => new EngineOptions
        {
            DedupeWindowMs = settings.Sniffer.DedupeWindowMs, Ports = c.Resolve<IPortEnumerator>(), UsbIds = settings.Sniffer.UsbIds,
            Claims = c.Resolve<PortClaims>(),
            BufferFrames = settings.Sniffer.BufferFrames, RecordDir = settings.Sniffer.RecordDir, Dissect = settings.Dissect.Enabled,
            RetryInitial = options.RetryInitial ?? TimeSpan.FromSeconds(2), RetryMax = options.RetryMax ?? TimeSpan.FromSeconds(10),
            DissectorModules = c.Resolve<IEnumerable<Dissection.IDissectorModule>>().ToList(),
        }).AsSelf().SingleInstance();

        // Externally owned: the shutdown step below disposes it at its place in the order, never the container.
        builder.Register(c =>
        {
            var specs = DongleSpecBuilder.Build(settings, c.Resolve<ISerialOpener>(), c.Resolve<IPortEnumerator>(), c.Resolve<PortClaims>());
            return new SnifferEngine(specs, c.Resolve<EngineOptions>(), null, c.Resolve<ILoggerFactory>().CreateLogger("engine"));
        }).AsSelf().As<ISnifferEngine>().SingleInstance().ExternallyOwned();
        builder.Register(c =>
        {
            var engine = c.Resolve<SnifferEngine>();
            return new ShutdownStep("engine", ShutdownOrder.Engine, () => engine.DisposeAsync());
        }).AsSelf();
    }
}
