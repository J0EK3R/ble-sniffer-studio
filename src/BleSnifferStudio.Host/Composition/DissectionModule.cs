// Autofac module of the protocol dissectors that are plugged into the engine.

using Autofac;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Dissectors;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Registers every <see cref="IDissectorModule"/>; the engine receives all of them. A later module (e.g. loaded
/// from a plug-in directory) only has to register one more <see cref="IDissectorModule"/>.
/// </summary>
public sealed class DissectionModule : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<DissectorsModule>().As<IDissectorModule>().SingleInstance(); // vendor protocols in advertising data
    }
}
