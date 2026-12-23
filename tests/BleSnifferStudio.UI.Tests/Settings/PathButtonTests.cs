// The path buttons: the pure locator (what Explorer gets) and the buttons on the Settings page (Windows app: Explorer and Choose;
// browser: copy only, never a call to the file actions).

using BleSnifferStudio.Config;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Components;
using BleSnifferStudio.UI.Pages;
using BleSnifferStudio.UI.SettingsPanel;
using Bunit;
using Xunit;

namespace BleSnifferStudio.UI.Tests.SettingsPanel;

public sealed class PathLocatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bss-loc-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, true);

    private static readonly TimeSpan Fast = TimeSpan.FromSeconds(5);

    /// <summary>
    /// An existing file is selected, an existing folder is opened.
    /// </summary>
    [Fact]
    public void FileAndFolderAreFound()
    {
        var file = Path.Combine(_root, "a.txt");
        File.WriteAllText(file, "x");
        Assert.Equal(new PathTarget(PathKind.File, file, ""), PathLocator.Locate(file, PathLocator.ProbeFileSystem, Fast));
        Assert.Equal(new PathTarget(PathKind.Directory, _root, ""), PathLocator.Locate(_root, PathLocator.ProbeFileSystem, Fast));
    }

    /// <summary>
    /// A missing file or folder opens the nearest existing parent.
    /// </summary>
    [Fact]
    public void MissingPathOpensTheNearestParent()
    {
        var missing = Path.Combine(_root, "no", "such", "file.log");
        var found = PathLocator.Locate(missing, PathLocator.ProbeFileSystem, Fast);
        Assert.Equal((PathKind.Directory, _root), (found.Kind, found.Path));
    }

    /// <summary>
    /// When nothing exists up to the root (a drive that is gone) the answer is "not reachable", not an exception.
    /// </summary>
    [Fact]
    public void VanishedDriveIsNotReachable()
    {
        var result = PathLocator.Locate(Path.Combine(_root, "x", "y"), _ => PathKind.Missing, Fast);
        Assert.False(result.Ok);
        Assert.Contains("not reachable", result.Message);
    }

    /// <summary>
    /// A file system that does not answer (an unreachable share) ends with a message after the timeout instead of hanging.
    /// </summary>
    [Fact]
    public void SlowFileSystemTimesOut()
    {
        using var release = new ManualResetEventSlim();
        var result = PathLocator.Locate(Path.Combine(_root, "share"), _ =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return PathKind.Directory;
        }, TimeSpan.FromMilliseconds(100));
        release.Set();
        Assert.False(result.Ok);
        Assert.Contains("network path is not reachable", result.Message);
    }

    /// <summary>
    /// Text that is no plain path is refused: empty, NUL, a URL, the device namespace.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\0b")]
    [InlineData("https://example.org/x")]
    [InlineData("file:///etc/passwd")]
    [InlineData(@"\\?\GLOBALROOT\Device\x")]
    public void NonPathsAreRefused(string raw)
    {
        var called = false;
        var result = PathLocator.Locate(raw, _ =>
        {
            called = true;
            return PathKind.Directory;
        }, Fast);
        Assert.False(result.Ok);
        Assert.False(called); // the file system is not even asked
    }

    /// <summary>
    /// A hostile name with quotes and switches stays one plain path (nothing is parsed out of it); it is only looked up.
    /// </summary>
    [Fact]
    public void QuotesAndSwitchesStayPartOfThePath()
    {
        var hostile = Path.Combine(_root, "a\" /x /e,C:\\");
        var asked = new List<string>();
        var result = PathLocator.Locate(hostile, p =>
        {
            asked.Add(p);
            return p == _root ? PathKind.Directory : PathKind.Missing;
        }, Fast);
        Assert.Equal((PathKind.Directory, _root), (result.Kind, result.Path)); // the parent that exists, not the hostile text
        Assert.Contains(asked, p => p.Contains("/x /e,", StringComparison.Ordinal)); // asked about as one name
    }

    /// <summary>
    /// The dialog starts in the folder of the path, or its nearest existing parent.
    /// </summary>
    [Fact]
    public void StartFolderIsAFolder()
    {
        var file = Path.Combine(_root, "a.txt");
        File.WriteAllText(file, "x");
        Assert.Equal(_root, PathLocator.StartFolder(file, PathLocator.ProbeFileSystem));
        Assert.Equal(_root, PathLocator.StartFolder(_root, PathLocator.ProbeFileSystem));
        Assert.Equal(_root, PathLocator.StartFolder(Path.Combine(_root, "gone", "x.log"), PathLocator.ProbeFileSystem));
        Assert.Null(PathLocator.StartFolder("", PathLocator.ProbeFileSystem));
    }
}

public sealed class PathButtonTests : BunitContext
{
    private sealed class FakeFiles : IFileActions
    {
        public List<string> Opened { get; } = [];

        public string? Choice { get; set; }

        public (PathChoice Kind, string? Start)? Asked { get; private set; }

        public void ShowInFolder(string path) => Opened.Add(path);

        public FileActionResult OpenLocation(string path)
        {
            Opened.Add(path);
            return new FileActionResult(true, "");
        }

        public Task<string?> ChooseAsync(PathChoice kind, string? startPath)
        {
            Asked = (kind, startPath);
            return Task.FromResult(Choice);
        }
    }

    private async Task<(IRenderedComponent<SettingsPage> Cut, FakeFiles? Files)> RenderAsync(string path, bool shell)
    {
        var rig = await EngineRig.CreateAsync();
        var files = shell ? new FakeFiles() : null;
        this.AddStudio(rig.Engine, rig.Dir, new FakeSettingsAccess(), files: files);
        return (Render<SettingsPage>(p => p.Add(x => x.Path, path)), files);
    }

    /// <summary>
    /// Windows app: every path of the Files page has an Explorer button that passes the absolute path.
    /// </summary>
    [Fact]
    public async Task ShellShowsExplorerButtonsOnTheFilesPage()
    {
        var (cut, files) = await RenderAsync("general/files", true);
        var buttons = cut.FindAll("button[aria-label^='Show ']");
        Assert.Equal(4, buttons.Count);
        await cut.Find("button[aria-label='Show config file in Explorer']").ClickAsync();
        await cut.Find("button[aria-label='Show recordings folder in Explorer']").ClickAsync();
        Assert.Equal(["/home/u/.config/ble-sniffer-studio/config.toml", "/home/u/recordings"], files!.Opened);
        Assert.Empty(cut.FindAll("button[aria-label^='Copy ']")); // the browser's button is not there
    }

    /// <summary>
    /// Windows app: a relative path of a setting is resolved against the config file's folder before Explorer gets it.
    /// </summary>
    [Fact]
    public async Task RelativePathIsResolvedLikeTheApplicationDoes()
    {
        var (cut, files) = await RenderAsync("capture/recording", true);
        await cut.Find("button[aria-label='Show Recording directory in Explorer']").ClickAsync();
        Assert.Equal([Path.Combine("/home/u/.config/ble-sniffer-studio", "recordings")], files!.Opened);
    }

    /// <summary>
    /// Windows app: Choose puts the chosen path into the draft (the field changes, the bar counts it); cancel changes nothing.
    /// </summary>
    [Fact]
    public async Task ChooseWritesTheDraftAndCancelDoesNot()
    {
        var (cut, files) = await RenderAsync("capture/recording", true);
        files!.Choice = null;
        await cut.Find("button[aria-label='Choose Recording directory']").ClickAsync();
        Assert.Equal((PathChoice.Folder, "/home/u/.config/ble-sniffer-studio/recordings"), files.Asked);
        Assert.Empty(cut.FindAll("#savebar-count"));
        files.Choice = "/data/new-rec";
        await cut.Find("button[aria-label='Choose Recording directory']").ClickAsync();
        Assert.Equal("/data/new-rec", cut.Find("#f-sniffer\\.record_dir").GetAttribute("value"));
        Assert.Equal("1 change", cut.Find("#savebar-count").TextContent);
    }

    /// <summary>
    /// Every path setting has the buttons, with the right kind of dialog.
    /// </summary>
    [Theory]
    [InlineData("access/token", "Token file", PathChoice.File)]
    [InlineData("general/logging", "Log file", PathChoice.SaveFile)]
    [InlineData("mqtt/broker", "CA certificate file", PathChoice.File)]
    public async Task PathSettingsHaveChooseButtons(string node, string label, PathChoice kind)
    {
        var (cut, files) = await RenderAsync(node, true);
        await cut.Find($"button[aria-label='Choose {label}']").ClickAsync();
        Assert.Equal(kind, files!.Asked!.Value.Kind);
    }

    /// <summary>
    /// Browser: only a copy button; no Explorer and no Choose button, so the file actions can never be reached.
    /// </summary>
    [Fact]
    public async Task BrowserOffersCopyOnly()
    {
        var (cut, _) = await RenderAsync("general/files", false);
        Assert.Empty(cut.FindAll("button[aria-label^='Show ']"));
        Assert.Empty(cut.FindAll("button[aria-label^='Choose ']"));
        Assert.Equal(4, cut.FindAll("button[aria-label^='Copy ']").Count);
        cut.Render(p => p.Add(x => x.Path, "capture/recording"));
        Assert.Empty(cut.FindAll("button[aria-label^='Choose ']"));
        Assert.NotEmpty(cut.FindAll("button[aria-label='Copy Recording directory']"));
    }

    /// <summary>
    /// A locked path (command line / environment) offers Explorer but not Choose.
    /// </summary>
    [Fact]
    public async Task LockedPathCannotBeChosen()
    {
        var rig = await EngineRig.CreateAsync();
        this.AddStudio(rig.Engine, rig.Dir, new FakeSettingsAccess("sniffer.record_dir"), files: new FakeFiles());
        var cut = Render<SettingsPage>(p => p.Add(x => x.Path, "capture/recording"));
        Assert.Empty(cut.FindAll("button[aria-label^='Choose ']"));
        Assert.NotEmpty(cut.FindAll("button[aria-label^='Show ']"));
    }
}
