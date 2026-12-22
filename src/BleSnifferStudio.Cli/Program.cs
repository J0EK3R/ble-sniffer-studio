// Entry point of the headless command line application (filled in by milestone M4).

namespace BleSnifferStudio.Cli;

/// <summary>
/// Process entry point.
/// </summary>
public static class Program
{
    /// <summary>
    /// Runs the application and returns the process exit code.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <returns>0 on a normal end.</returns>
    public static int Main(string[] args)
    {
        Console.WriteLine($"{StudioInfo.Name} {StudioInfo.Version}");
        return 0;
    }
}
