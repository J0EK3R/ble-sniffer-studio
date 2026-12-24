// The packaging files travel with the code: their content must not drift from the product.

using System.Xml.Linq;
using Xunit;

namespace BleSnifferStudio.App.Desktop.Tests;

public sealed class PackagingFileTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "BleSnifferStudio.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("solution file not found");
    }

    // The value of a key of the flat plist dictionary.
    private static string PlistValue(XDocument plist, string key)
    {
        var dict = plist.Root!.Element("dict")!;
        var keyElement = dict.Elements("key").Single(k => k.Value == key);
        return keyElement.ElementsAfterSelf().First().Name.LocalName == "string" ? keyElement.ElementsAfterSelf().First().Value : keyElement.ElementsAfterSelf().First().Name.LocalName;
    }

    /// <summary>
    /// Info.plist is well formed XML, names the executable the start project builds and carries the product version.
    /// </summary>
    [Fact]
    public void InfoPlistMatchesTheProduct()
    {
        var root = RepoRoot();
        var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null };
        using var reader = System.Xml.XmlReader.Create(Path.Combine(root, "packaging", "macos", "Info.plist"), settings);
        var plist = XDocument.Load(reader);
        var version = (string)XDocument.Load(Path.Combine(root, "Directory.Build.props")).Descendants("Version").Single();
        Assert.Equal(version, PlistValue(plist, "CFBundleShortVersionString"));
        Assert.Equal(version, PlistValue(plist, "CFBundleVersion"));
        Assert.Equal("true", PlistValue(plist, "NSHighResolutionCapable"));
        // the bundle executable is the launcher, which starts the program the project builds
        Assert.Equal("ble-sniffer-studio", PlistValue(plist, "CFBundleExecutable"));
        var assembly = (string)XDocument.Load(Path.Combine(root, "src", "BleSnifferStudio.App.MacOS", "BleSnifferStudio.App.MacOS.csproj")).Descendants("AssemblyName").Single();
        Assert.Contains("Resources/app/" + assembly, File.ReadAllText(Path.Combine(root, "packaging", "macos", "launcher.sh")));
    }

    /// <summary>
    /// The systemd unit runs the program as its own user in the dialout group, with a state directory, and the udev rule names the dongle ids.
    /// </summary>
    [Fact]
    public void UnitAndRuleHaveTheDocumentedShape()
    {
        var root = RepoRoot();
        var unit = File.ReadAllText(Path.Combine(root, "packaging", "linux", "ble-sniffer-studio.service"));
        Assert.Contains("User=ble-sniffer", unit);
        Assert.Contains("SupplementaryGroups=dialout", unit);
        Assert.Contains("StateDirectory=ble-sniffer-studio", unit);
        Assert.Contains("KillSignal=SIGTERM", unit);
        Assert.Contains("NoNewPrivileges=true", unit);
        var rule = File.ReadAllText(Path.Combine(root, "packaging", "linux", "99-ble-sniffer.rules"));
        Assert.Contains("2fe3", rule);
        Assert.Contains("0100", rule);
        Assert.Contains("ID_MM_DEVICE_IGNORE", rule);
        var automount = File.ReadAllText(Path.Combine(root, "packaging", "linux", "99-uf2boot-automount.rules"));
        Assert.StartsWith("# ble-sniffer-studio automount\n", automount);
        Assert.Contains("ID_FS_LABEL}==\"UF2BOOT\"", automount);
        Assert.Contains("systemd-mount", automount);
        Assert.Contains("@USER@", automount);
    }
}
