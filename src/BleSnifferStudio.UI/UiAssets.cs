// Static assets of the UI that other hosts need (the login page is rendered by the Host without Blazor).

namespace BleSnifferStudio.UI;

/// <summary>
/// Embedded UI resources.
/// </summary>
public static class UiAssets
{
    /// <summary>
    /// The stylesheet of the whole UI.
    /// </summary>
    public static string Css { get; } = Load();

    private static string Load()
    {
        using var stream = typeof(UiAssets).Assembly.GetManifestResourceStream("app.css")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
