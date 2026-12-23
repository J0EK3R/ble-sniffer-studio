// Platform module of the command line program.

using Autofac;
using BleSnifferStudio.Host.Composition;

namespace BleSnifferStudio.Cli;

/// <summary>
/// What only the console program contributes: log lines on stderr (stdout stays free for output such as tokens).
/// </summary>
public sealed class CliModule : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterInstance(new ConsoleLogging()).AsSelf();
    }
}
