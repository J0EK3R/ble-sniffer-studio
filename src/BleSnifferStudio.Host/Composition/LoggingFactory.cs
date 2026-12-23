// Builds the logger factory of the application (activity feed, optional console, optional rotating file).

using BleSnifferStudio.Config;
using BleSnifferStudio.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Creates the one <see cref="ILoggerFactory"/> every component logs through.
/// </summary>
internal static class LoggingFactory
{
    /// <summary>
    /// Console (stderr) plus optional rotating file, filtered by the configured level.
    /// </summary>
    /// <param name="settings">Log level and file.</param>
    /// <param name="console">Whether lines also go to the console.</param>
    /// <param name="activity">The feed the UI shows.</param>
    public static ILoggerFactory Create(Settings settings, bool console, ActivityLog activity)
    {
        var level = settings.Log.Level.ToUpperInvariant() switch
        {
            "DEBUG" => LogLevel.Debug, "WARNING" => LogLevel.Warning, "ERROR" => LogLevel.Error, _ => LogLevel.Information,
        };
        return LoggerFactory.Create(b =>
        {
            b.SetMinimumLevel(level);
            b.AddFilter("Microsoft", LogLevel.Warning); // Kestrel chatter only on problems
            // an open browser tab of a previous run posts a form the new run cannot validate; the framework recovers by
            // itself, so its stack trace is only noise
            // the key ring is a user-only directory (documented); the warning about an unencrypted key ring only alarms
            b.AddFilter("Microsoft.AspNetCore.DataProtection.KeyManagement.XmlKeyManager", LogLevel.Error);
            b.AddFilter("Microsoft.AspNetCore.Antiforgery.DefaultAntiforgery", LogLevel.None);
            b.AddProvider(new ActivityLogProvider(activity));
            if (console)
            {
                b.AddSimpleConsole(o =>
                {
                    o.SingleLine = true;
                    o.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
                });
                b.Services.Configure<Microsoft.Extensions.Logging.Console.ConsoleLoggerOptions>(o => o.LogToStandardErrorThreshold = LogLevel.Trace); // stdout stays free
            }

            if (!string.IsNullOrEmpty(settings.Log.File))
            {
                b.AddProvider(new FileLoggerProvider(settings.Log.File));
            }
        });
    }
}
