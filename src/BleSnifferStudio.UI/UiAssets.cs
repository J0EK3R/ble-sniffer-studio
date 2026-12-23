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
}
