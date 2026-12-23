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
    public static string Css { get; } = Load("app.css");

    /// <summary>
    /// Browser helpers (clipboard, theme, form post); the layout evaluates them once per page load.
    /// </summary>
    public static string Js { get; } = Load("studio.js");

    /// <summary>
    /// The app icon as SVG (the simplified drawing for small sizes), served as <c>/favicon.svg</c>.
    /// </summary>
    public static ReadOnlyMemory<byte> FaviconSvg { get; } = LoadBytes("favicon.svg");

    /// <summary>
    /// The app icon with all bitmap sizes, served as <c>/favicon.ico</c> for browsers without SVG favicons.
    /// </summary>
    public static ReadOnlyMemory<byte> FaviconIco { get; } = LoadBytes("favicon.ico");

    /// <summary>
    /// The app icon as a data address for the logo in the navigation: no request, so the same in browser and window.
    /// </summary>
    public static string LogoUri { get; } = "data:image/svg+xml;base64," + Convert.ToBase64String(FaviconSvg.Span);

    /// <summary>
    /// The favicon elements for the head of every page served to a browser: SVG, and the ICO as fallback.
    /// </summary>
    public const string FaviconLinks =
        "<link rel=\"icon\" href=\"/favicon.ico\" sizes=\"32x32\"><link rel=\"icon\" href=\"/favicon.svg\" type=\"image/svg+xml\">";

    /// <summary>
    /// Runs in the head of every page, before anything is painted: applies the remembered theme so that a dark choice
    /// never flashes light while the page loads.
    /// </summary>
    public const string ThemeBootstrap =
        "try{var t=localStorage.getItem('bss-theme');if(t==='dark'||t==='light'){document.documentElement.setAttribute('data-theme',t);}}catch(e){}";

    /// <summary>
    /// Page background and colour scheme for the very first paint. The full stylesheet arrives with the first render of
    /// the layout; until then a dark page would show the browser's white. Same colours as the palettes of app.css.
    /// </summary>
    public const string EarlyCss =
        "html[data-theme=dark]{background:#11151c;color-scheme:dark}html[data-theme=light]{background:#f6f7f9;color-scheme:light}" +
        "@media(prefers-color-scheme:dark){html:not([data-theme]){background:#11151c}}";

    private static string Load(string name)
    {
        using var stream = typeof(UiAssets).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static byte[] LoadBytes(string name)
    {
        using var stream = typeof(UiAssets).Assembly.GetManifestResourceStream(name)!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
