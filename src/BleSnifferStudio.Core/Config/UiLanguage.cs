// The language of the user interface: the three values of [ui] language and how they turn into a culture.
//
// Only English and German exist. "system" follows the browser (Accept-Language) or the operating system; anything that is
// not German resolves to English, so an unsupported system language never ends in a blank or half translated page.

using System.Globalization;
using System.Runtime.InteropServices;

namespace BleSnifferStudio.Config;

/// <summary>
/// The supported UI languages and the rules that map a setting or a list of preferred cultures to one of them.
/// </summary>
public static class UiLanguage
{
    /// <summary>
    /// Follow the browser or the operating system.
    /// </summary>
    public const string System = "system";

    /// <summary>
    /// English (the neutral language of the resources).
    /// </summary>
    public const string English = "en";

    /// <summary>
    /// German.
    /// </summary>
    public const string German = "de";

    /// <summary>
    /// The values of the setting in display order.
    /// </summary>
    public static IReadOnlyList<string> Values { get; } = [System, English, German];

    /// <summary>
    /// The concrete languages the resources exist for.
    /// </summary>
    public static IReadOnlyList<string> Supported { get; } = [English, German];

    /// <summary>
    /// True when <paramref name="value"/> is one of <see cref="Values"/> (lower case).
    /// </summary>
    public static bool IsValid(string? value) => value is not null && Values.Contains(value);

    /// <summary>
    /// The concrete language (<c>en</c> or <c>de</c>) of a setting value. <c>system</c> and unknown values look at
    /// <paramref name="preferred"/> in order (culture names such as <c>de-AT</c>) and take the first supported language;
    /// English when there is none.
    /// </summary>
    /// <param name="setting">The value of <c>[ui] language</c>.</param>
    /// <param name="preferred">Cultures the user prefers, best first (browser header or operating system), or null.</param>
    public static string Resolve(string? setting, IEnumerable<string>? preferred = null)
    {
        if (setting is English or German)
        {
            return setting;
        }

        foreach (var name in preferred ?? [])
        {
            var language = name.Split('-', '_', ';')[0].Trim().ToLowerInvariant();
            if (Supported.Contains(language))
            {
                return language;
            }
        }

        return English;
    }

    /// <summary>
    /// Sets the default UI culture of the process to the language of the setting (<c>system</c> looks at the operating system).
    /// A Blazor circuit of the web UI starts in the culture of its request instead; the windows use this one.
    /// </summary>
    /// <param name="setting">The value of <c>[ui] language</c>.</param>
    public static void Apply(string? setting)
    {
        var culture = CultureInfo.GetCultureInfo(Resolve(setting, OperatingSystemLanguages()));
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture; // the calling thread has its own value already
    }

    /// <summary>
    /// The language of the operating system as culture names, best first. The application runs with invariant globalization
    /// (no ICU), so the .NET culture of the machine is not available: Windows is asked directly, Linux and macOS use the
    /// usual environment variables (<c>LC_ALL</c>, <c>LC_MESSAGES</c>, <c>LANGUAGE</c>, <c>LANG</c>).
    /// </summary>
    public static IReadOnlyList<string> OperatingSystemLanguages()
    {
        if (OperatingSystem.IsWindows())
        {
            // LANGID: the low 10 bits are the primary language (0x07 German, 0x09 English)
            return (GetUserDefaultUILanguage() & 0x3FF) == 0x07 ? [German] : [English];
        }

        return new[] { "LC_ALL", "LC_MESSAGES", "LANGUAGE", "LANG" }
            .Select(Environment.GetEnvironmentVariable)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .SelectMany(v => v!.Split(':')) // LANGUAGE is a colon separated list
            .Select(v => v.Split('.', '@')[0]) // de_DE.UTF-8@euro -> de_DE
            .ToList();
    }

    [DllImport("kernel32.dll")]
    private static extern ushort GetUserDefaultUILanguage();
}
