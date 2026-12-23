// Autofac module of the MQTT publisher and its secret.

using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Registers the connection source, the secret store, the <see cref="MqttHost"/> that owns the publisher (always: MQTT
/// can be switched on while the program runs) and its shutdown step.
/// </summary>
/// <param name="settings">Effective settings.</param>
public sealed class MqttModule(Settings settings) : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<MqttConnectionSource>().AsSelf().SingleInstance();
        // DPAPI on Windows, a user-only file elsewhere; no data directory (tests) = no secret store
        if (settings.DataDir is { } dir)
        {
            var secrets = Path.Combine(dir, "secrets");
            ISecretStore store = OperatingSystem.IsWindows() ? new DpapiSecretStore(secrets) : new FileSecretStore(secrets);
            builder.RegisterInstance(store).As<ISecretStore>().ExternallyOwned();
        }

        // Externally owned: the shutdown step publishes "offline" while the engine still exists.
        builder.Register(c => new MqttHost(settings, c.Resolve<SnifferEngine>(), c.Resolve<MqttConnectionSource>(), c.ResolveOptional<ISecretStore>(),
                c.Resolve<ILoggerFactory>().CreateLogger("mqtt")))
            .AsSelf().SingleInstance().ExternallyOwned();
        builder.Register(c =>
        {
            var mqtt = c.Resolve<MqttHost>();
            return new ShutdownStep("MQTT", ShutdownOrder.Mqtt, () => mqtt.DisposeAsync());
        }).AsSelf();
    }
}
