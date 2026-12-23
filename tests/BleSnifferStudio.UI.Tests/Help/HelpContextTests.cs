// Tests of the table page -> help topic.

using System.Reflection;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI.Help;
using BleSnifferStudio.UI.SettingsPanel;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace BleSnifferStudio.UI.Tests.Help;

public sealed class HelpContextTests
{
    [Theory]
    [InlineData("", "pages/live")]
    [InlineData("dongles", "pages/dongles")]
    [InlineData("devices", "pages/devices")]
    [InlineData("connections", "pages/connections")]
    [InlineData("configure", "pages/configure")]
    [InlineData("recordings", "pages/recordings")]
    [InlineData("status", "pages/status")]
    [InlineData("settings", "settings/general")]
    [InlineData("settings/", "settings/general")]
    [InlineData("Settings?x=1", "settings/general")]
    [InlineData("settings/mqtt", "settings/mqtt")]
    [InlineData("settings/mqtt/broker", "settings/mqtt")]
    [InlineData("settings/mqtt/home-assistant?x=1", "settings/home-assistant")]
    [InlineData("settings/dongles/firmware", "settings/firmware")]
    [InlineData("settings/access/token", "settings/token")]
    [InlineData("settings/general/appearance", "settings/appearance")]
    [InlineData("settings/nowhere", "pages/settings")]
    [InlineData("configure?dongle=d1", "pages/configure")]
    [InlineData("?x=1", "pages/live")]
    [InlineData("help", "index")]
    [InlineData("help/pages/live", "index")]
    [InlineData("nothing-here", "index")]
    [InlineData(null, "pages/live")]
    public void PageLeadsToItsTopic(string? path, string expected) => Assert.Equal(expected, HelpContext.TopicForPath(path));

    /// <summary>
    /// Every page of the UI assembly (found by its route) has a topic of its own; a new page without an entry fails here.
    /// </summary>
    [Fact]
    public void EveryPageRouteHasItsOwnTopic()
    {
        var routes = typeof(HelpContext).Assembly.GetTypes()
            .SelectMany(t => t.GetCustomAttributes<RouteAttribute>())
            .Select(r => r.Template.Trim('/'))
            .Where(t => t != "help" && !t.StartsWith("help/", StringComparison.Ordinal))
            .Where(t => t != "settings/{*Path}") // the catch-all of the settings tree: its nodes are checked below
            .ToList();
        Assert.Contains("", routes);
        Assert.Contains("dongles", routes);
        foreach (var route in routes)
        {
            Assert.NotEqual(HelpTopics.Index, HelpContext.TopicForPath(route));
        }

        Assert.Equal(routes.Order(), HelpContext.PagePaths.Order()); // the table has no entry without a page either
        Assert.Contains(typeof(HelpContext).Assembly.GetTypes().SelectMany(t => t.GetCustomAttributes<RouteAttribute>()), r => r.Template == "/settings/{*Path}");
        Assert.All(SettingsTree.All, n => Assert.Equal(n.HelpTopic, HelpContext.TopicForPath("settings/" + n.Path)));
    }
}
