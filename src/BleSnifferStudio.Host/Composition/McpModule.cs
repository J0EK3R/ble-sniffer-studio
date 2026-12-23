// Autofac module of the MCP tool dispatcher.

using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.Mcp;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Registers limits, tool context and the dispatcher; nothing when MCP is switched off.
/// </summary>
/// <param name="settings">Effective settings.</param>
public sealed class McpModule(Settings settings) : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        if (!settings.Mcp.Enabled)
        {
            return;
        }

        builder.RegisterInstance(new Limits(settings.Mcp.MaxResponseChars, settings.Mcp.MaxWaitS)).AsSelf();
        builder.Register(c =>
        {
            var mqtt = c.Resolve<MqttHost>(); // follows a publisher that is replaced at run time; null state = MQTT off
            return new ToolContext(c.Resolve<Engine.SnifferEngine>(), c.Resolve<Limits>(), mqtt.Status);
        }).AsSelf().SingleInstance();
        builder.Register(c => new McpDispatcher(c.Resolve<ToolContext>(), c.Resolve<ILoggerFactory>().CreateLogger("mcp"))).AsSelf().SingleInstance();
    }
}
