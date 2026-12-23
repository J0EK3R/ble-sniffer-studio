// One step of the orderly shutdown, contributed by the module that owns the component.

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Fixed positions of the shutdown steps (lower runs first). The gaps leave room for steps of later modules.
/// </summary>
public static class ShutdownOrder
{
    /// <summary>Web server: no request may reach the engine any more.</summary>
    public const int Web = 100;

    /// <summary>MQTT publisher: publishes "offline" while the engine still exists.</summary>
    public const int Mqtt = 200;

    /// <summary>Engine: stops the dongle and releases the port; always the last component.</summary>
    public const int Engine = 300;
}

/// <summary>
/// A named, ordered disposal of one component. The components behind the steps are registered as externally owned, so
/// the container never disposes them itself: <see cref="StudioApp.StopAsync"/> runs the steps in order, each exactly
/// once, and a failing step does not keep the following ones from running.
/// </summary>
/// <param name="Name">Shown in the log when the step fails.</param>
/// <param name="Order">Position, see <see cref="ShutdownOrder"/>.</param>
/// <param name="Run">Disposes the component.</param>
public sealed record ShutdownStep(string Name, int Order, Func<ValueTask> Run);
