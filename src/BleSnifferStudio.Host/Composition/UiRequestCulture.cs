// The culture of a web request: the language of the settings, or the language of the browser when the setting is "system".

using BleSnifferStudio.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using System.Globalization;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Builds the request localization of the web UI. There are exactly two cultures (English, German); the one request culture
/// provider reads <c>[ui] language</c> from the live settings on every request, so a saved change applies to the next page
/// load without a restart.
/// </summary>
public static class UiRequestCulture
{
    /// <summary>
    /// The options for <c>UseRequestLocalization</c>.
    /// </summary>
    /// <param name="settings">The live settings (the language may change while the application runs).</param>
    public static RequestLocalizationOptions Options(Settings settings)
    {
        var cultures = UiLanguage.Supported.Select(CultureInfo.GetCultureInfo).ToList();
        var options = new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(UiLanguage.English),
            SupportedCultures = cultures,
            SupportedUICultures = cultures,
        };
        // the framework's providers (query string, cookie, Accept-Language) would let a request override the setting
        options.RequestCultureProviders.Clear();
        options.RequestCultureProviders.Add(new CustomRequestCultureProvider(context => Task.FromResult<ProviderCultureResult?>(
            new ProviderCultureResult(Resolve(settings.Ui.Language, context.Request)))));
        return options;
    }

    /// <summary>
    /// The language of one request: the setting, or for <c>system</c> the best language of the Accept-Language header.
    /// </summary>
    /// <param name="setting">The value of <c>[ui] language</c>.</param>
    /// <param name="request">The request.</param>
    public static string Resolve(string setting, HttpRequest request)
    {
        var preferred = request.GetTypedHeaders().AcceptLanguage
            .OrderByDescending(l => l.Quality ?? 1.0)
            .Select(l => l.Value.ToString());
        return UiLanguage.Resolve(setting, preferred);
    }
}
