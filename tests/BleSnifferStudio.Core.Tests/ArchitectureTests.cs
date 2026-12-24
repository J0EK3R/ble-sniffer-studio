// Guards the layering of the solution: dependency directions must not be violated (plan section 4).

using System.Xml.Linq;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Reads the project files and checks the allowed project references.
/// </summary>
public class ArchitectureTests
{
    // Allowed project references per project (everything else is a violation).
    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["BleSnifferStudio.Core"] = [],
        ["BleSnifferStudio.Dissectors"] = ["BleSnifferStudio.Core"],
        ["BleSnifferStudio.Mcp"] = ["BleSnifferStudio.Core"],
        ["BleSnifferStudio.Mqtt"] = ["BleSnifferStudio.Core"],
        ["BleSnifferStudio.UI"] = ["BleSnifferStudio.Core", "BleSnifferStudio.Mcp"],
        ["BleSnifferStudio.Host"] = ["BleSnifferStudio.Core", "BleSnifferStudio.Dissectors", "BleSnifferStudio.Mcp", "BleSnifferStudio.Mqtt", "BleSnifferStudio.UI"],
        ["BleSnifferStudio.Cli"] = ["BleSnifferStudio.Host"],
        ["BleSnifferStudio.App.Windows"] = ["BleSnifferStudio.Host", "BleSnifferStudio.UI"],
        // the Linux and macOS start projects are thin: everything they share is in the desktop shell
        ["BleSnifferStudio.App.Desktop"] = ["BleSnifferStudio.Host", "BleSnifferStudio.UI"],
        ["BleSnifferStudio.App.Linux"] = ["BleSnifferStudio.App.Desktop"],
        ["BleSnifferStudio.App.MacOS"] = ["BleSnifferStudio.App.Desktop"],
    };

    /// <summary>
    /// Finds the repository root by walking up to the solution file.
    /// </summary>
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "BleSnifferStudio.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("solution file not found");
    }

    /// <summary>
    /// Every source project references only the projects the layering allows.
    /// </summary>
    [Fact]
    public void ProjectReferencesFollowTheLayering()
    {
        foreach (var (project, allowed) in Allowed)
        {
            var path = Path.Combine(RepoRoot(), "src", project, project + ".csproj");
            var references = XDocument.Load(path).Descendants("ProjectReference")
                .Select(e => Path.GetFileNameWithoutExtension(((string)e.Attribute("Include")!).Replace('\\', '/')))
                .ToArray();
            Assert.All(references, r => Assert.Contains(r, allowed));
        }
    }

    /// <summary>
    /// Core must stay free of ASP.NET and UI frameworks.
    /// </summary>
    [Fact]
    public void CoreHasNoFrameworkReference()
    {
        var path = Path.Combine(RepoRoot(), "src", "BleSnifferStudio.Core", "BleSnifferStudio.Core.csproj");
        var doc = XDocument.Load(path);
        Assert.Empty(doc.Descendants("FrameworkReference"));
        Assert.DoesNotContain("Sdk.Web", (string)doc.Root!.Attribute("Sdk")!);
    }

    /// <summary>
    /// The libraries use constructor injection only: no container package and no Autofac namespace outside the
    /// composition projects (Host and the two start projects).
    /// </summary>
    [Fact]
    public void LibrariesAreFreeOfTheContainer()
    {
        foreach (var project in new[] { "Core", "Dissectors", "Mcp", "Mqtt", "UI" })
        {
            var dir = Path.Combine(RepoRoot(), "src", "BleSnifferStudio." + project);
            Assert.DoesNotContain("Autofac", File.ReadAllText(Path.Combine(dir, "BleSnifferStudio." + project + ".csproj")));
            var sources = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                .Where(f => (f.EndsWith(".cs") || f.EndsWith(".razor")) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar));
            Assert.All(sources, f => Assert.DoesNotContain("Autofac", File.ReadAllText(f)));
        }
    }

    /// <summary>
    /// The product identity is wired up.
    /// </summary>
    [Fact]
    public void StudioInfoHasNameAndVersion()
    {
        Assert.Equal("ble-sniffer-studio", StudioInfo.Name);
        Assert.Matches(@"^\d+\.\d+\.\d+$", StudioInfo.Version);

        // The single source of the version is Directory.Build.props.
        var props = File.ReadAllText(Path.Combine(RepoRoot(), "Directory.Build.props"));
        Assert.Contains($"<Version>{StudioInfo.Version}</Version>", props);
    }
}
