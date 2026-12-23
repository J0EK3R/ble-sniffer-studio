// Autofac module of the MQTT publisher.

using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Mqtt;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Registers the publisher, subscribes it to the engine and adds its shutdown step; nothing when MQTT is off.
/// </summary>
/// <param name="settings">Effective settings.</param>
public sealed class MqttModule(Settings settings) : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        if (!settings.Mqtt.Enabled)
        {
            return;
        }

        builder.Register(c => c.Resolve<StudioOptions>().MqttConnections ?? new MqttNetConnectionFactory(settings.Mqtt))
            .As<IMqttConnectionFactory>().SingleInstance();
        // Externally owned: the shutdown step publishes "offline" while the engine still exists.
        builder.Register(c =>
            {
                var engine = c.Resolve<SnifferEngine>();
                return new MqttPublisher(settings.Mqtt, engine.Status, c.Resolve<IMqttConnectionFactory>(), null, null,
                    c.Resolve<ILoggerFactory>().CreateLogger("mqtt"), settings.Dissect.MqttDecoded ? engine.Dissection : null);
            })
            .AsSelf().SingleInstance().ExternallyOwned()
            .OnActivated(e => e.Context.Resolve<SnifferEngine>().Subscribe(e.Instance)); // the publisher receives every frame
        builder.Register(c =>
        {
            var mqtt = c.Resolve<MqttPublisher>();
            return new ShutdownStep("MQTT", ShutdownOrder.Mqtt, () => mqtt.DisposeAsync());
        }).AsSelf();
    }
}
