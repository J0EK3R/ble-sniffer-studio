// Tests of the table page -> help topic.

using System.Reflection;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI.Help;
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
    [InlineData("settings", "pages/settings")]
    [InlineData("settings/", "pages/settings")]
    [InlineData("Settings?x=1", "pages/settings")]
    [InlineData("configure?dongle=d1", "pages/configure")]
    [InlineData("?x=1", "pages/live")]
    [InlineData("help", "index")]
    [InlineData("help/pages/live", "index")]
    [InlineData("nothing-here", "index")]
    [InlineData(null, "pages/live")]
    public void PageLeadsToItsTopic(string? path, string expected) => Assert.Equal(expected, HelpContext.TopicForPath(path));

    [Theory]
    [InlineData("Access token", "settings/token")]
    [InlineData("Appearance", "settings/appearance")]
    [InlineData("Files", "pages/settings")]
    [InlineData("Dongles", "settings/dongles")]
    [InlineData("MCP and web listener", "settings/listener")]
    [InlineData("Dongle and capture", "settings/dongle")]
    [InlineData("MQTT", "settings/mqtt")]
    [InlineData("Home Assistant", "settings/home-assistant")]
    [InlineData("Protocol dissection", "settings/dissection")]
    [InlineData("Logging", "settings/logging")]
    [InlineData("A group of the future", "pages/settings")]
    public void CardLeadsToItsTopic(string caption, string expected) => Assert.Equal(expected, HelpContext.TopicForCard(caption));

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
            .ToList();
        Assert.Contains("", routes);
        Assert.Contains("dongles", routes);
        foreach (var route in routes)
        {
            Assert.NotEqual(HelpTopics.Index, HelpContext.TopicForPath(route));
        }

        Assert.Equal(routes.Order(), HelpContext.PagePaths.Order()); // the table has no entry without a page either
    }

    /// <summary>
    /// Every group of the settings catalog has its own topic, not the fallback of the overview.
    /// </summary>
    [Fact]
    public void EverySettingsGroupHasItsOwnTopic()
    {
        foreach (var group in SettingsCatalog.Fields.Select(f => f.Group).Distinct())
        {
            Assert.True(HelpContext.HasCard(group), group);
            Assert.NotEqual("pages/settings", HelpContext.TopicForCard(group));
        }
    }
}
