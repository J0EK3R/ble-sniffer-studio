// The command lines of the Linux and macOS platform commands and of the services built on them (a fake runner starts nothing).

using BleSnifferStudio.App.Desktop.Unix;
using BleSnifferStudio.App.Linux;
using BleSnifferStudio.App.MacOS;
using BleSnifferStudio.UI;
using BleSnifferStudio.UI.SettingsPanel;
using Xunit;

namespace BleSnifferStudio.App.Desktop.Tests;

public sealed class PlatformCommandTests
{
    // A PATH with the given tools.
    private static LinuxCommands Linux(Dictionary<string, string> env, params string[] tools) =>
        new(env, new ExecutableFinder(path => tools.Contains(Path.GetFileName(path)) && path.StartsWith("/usr/bin/", StringComparison.Ordinal)));

    private static Dictionary<string, string> Env(params (string Key, string Value)[] pairs) =>
        new(pairs.Select(p => KeyValuePair.Create(p.Key, p.Value))) { ["PATH"] = "/usr/local/bin:/usr/bin" };

    /// <summary>
    /// A folder is opened with xdg-open, a file opens its folder (selecting is not portable).
    /// </summary>
    [Fact]
    public void LinuxShowsFoldersAndParentsOfFiles()
    {
        var linux = Linux(Env());
        Assert.Equal(new ProcessCall("xdg-open", ["/home/u/rec"]), linux.ShowLocation(new PathTarget(PathKind.Directory, "/home/u/rec", "")));
        Assert.Equal(new ProcessCall("xdg-open", ["/home/u/rec"]), linux.ShowLocation(new PathTarget(PathKind.File, "/home/u/rec/a.bin", "")));
        Assert.Equal(new ProcessCall("xdg-open", ["http://localhost:8780/login?code=c"]), linux.OpenUrl("http://localhost:8780/login?code=c"));
    }

    /// <summary>
    /// A display is an X11 or a Wayland session.
    /// </summary>
    [Theory]
    [InlineData("", "", false)]
    [InlineData(":0", "", true)]
    [InlineData("", "wayland-0", true)]
    public void LinuxDisplayDetection(string display, string wayland, bool expected) =>
        Assert.Equal(expected, Linux(Env(("DISPLAY", display), ("WAYLAND_DISPLAY", wayland))).HasDisplay);

    /// <summary>
    /// Wayland prefers wl-copy, X11 uses xclip then xsel; the text goes to stdin, never into the arguments.
    /// </summary>
    [Fact]
    public void LinuxChoosesTheClipboardTool()
    {
        var wayland = Linux(Env(("WAYLAND_DISPLAY", "wayland-0")), "wl-copy", "xclip").CopyToClipboard("secret");
        Assert.Equal(new ProcessCall("/usr/bin/wl-copy", [], "secret"), wayland);
        var x11 = Linux(Env(("DISPLAY", ":0")), "wl-copy", "xclip", "xsel").CopyToClipboard("t");
        Assert.Equal(new ProcessCall("/usr/bin/xclip", ["-selection", "clipboard"], "t"), x11);
        var xsel = Linux(Env(("DISPLAY", ":0")), "xsel").CopyToClipboard("t");
        Assert.Equal(new ProcessCall("/usr/bin/xsel", ["--clipboard", "--input"], "t"), xsel);
        Assert.Null(Linux(Env(("DISPLAY", ":0")), "wl-copy").CopyToClipboard("t")); // wl-copy does not work in an X11 session
        Assert.Null(Linux(Env()).CopyToClipboard("t"));
    }

    /// <summary>
    /// The PATH lookup ignores relative entries and names with a slash.
    /// </summary>
    [Fact]
    public void ExecutableFinderRefusesRelativePathEntries()
    {
        var finder = new ExecutableFinder(_ => true);
        Assert.Null(finder.Find("xclip", "bin:."));
        Assert.Null(finder.Find("../xclip", "/usr/bin"));
        Assert.Null(finder.Find("xclip", null));
        Assert.Equal("/usr/bin/xclip", finder.Find("xclip", "rel:/usr/bin"));
    }

    /// <summary>
    /// macOS: open -R selects a file, open opens a folder, pbcopy copies; absolute paths of the system tools.
    /// </summary>
    [Fact]
    public void MacUsesOpenAndPbcopy()
    {
        var mac = new MacCommands();
        Assert.Equal(new ProcessCall("/usr/bin/open", ["-R", "/Users/u/a.bin"]), mac.ShowLocation(new PathTarget(PathKind.File, "/Users/u/a.bin", "")));
        Assert.Equal(new ProcessCall("/usr/bin/open", ["/Users/u"]), mac.ShowLocation(new PathTarget(PathKind.Directory, "/Users/u", "")));
        Assert.Equal(new ProcessCall("/usr/bin/pbcopy", [], "x"), mac.CopyToClipboard("x"));
        Assert.Equal(new ProcessCall("/usr/bin/open", ["http://localhost/"]), mac.OpenUrl("http://localhost/"));
        Assert.True(mac.HasDisplay);
    }

    // Records the calls and answers with a fixed result.
    private sealed class FakeRunner(ProcessResult result) : IProcessRunner
    {
        public List<ProcessCall> Calls { get; } = [];

        public Task<ProcessResult> RunAsync(ProcessCall call, TimeSpan wait)
        {
            Calls.Add(call);
            return Task.FromResult(result);
        }
    }

    /// <summary>
    /// The clipboard copies through the tool; no tool or a failing tool gives false, not an exception.
    /// </summary>
    [Fact]
    public async Task ClipboardReportsFailureCleanly()
    {
        var ok = new FakeRunner(new ProcessResult(true, 0, ""));
        Assert.True(await new UnixClipboard(Linux(Env(("DISPLAY", ":0")), "xclip"), ok).CopyAsync("t"));
        Assert.Single(ok.Calls);
        var none = new FakeRunner(new ProcessResult(true, 0, ""));
        Assert.False(await new UnixClipboard(Linux(Env()), none).CopyAsync("t"));
        Assert.Empty(none.Calls);
        Assert.False(await new UnixClipboard(new MacCommands(), new FakeRunner(new ProcessResult(false, -1, "missing"))).CopyAsync("t"));
        Assert.False(await new UnixClipboard(new MacCommands(), new FakeRunner(new ProcessResult(true, 1, "denied"))).CopyAsync("t"));
    }

    /// <summary>
    /// "Show in file manager": a good path starts the tool; a refused path (quote, URL) and a failing tool give a message and start nothing / report it.
    /// </summary>
    [Fact]
    public async Task FileManagerRefusesBadPathsAndReportsFailures()
    {
        var dir = Path.GetTempPath();
        var runner = new FakeRunner(new ProcessResult(true, 0, ""));
        var actions = new UnixFileActions(Linux(Env()), runner, new WindowDialogs());
        var result = await actions.OpenLocationAsync(dir);
        Assert.True(result.Ok);
        Assert.Equal("xdg-open", Assert.Single(runner.Calls).File);

        runner.Calls.Clear();
        Assert.False((await actions.OpenLocationAsync("http://evil/")).Ok);
        Assert.False((await actions.OpenLocationAsync("/tmp/\"x")).Ok);
        Assert.Empty(runner.Calls);

        var failing = new UnixFileActions(Linux(Env()), new FakeRunner(new ProcessResult(false, -1, "xdg-open: not found")), new WindowDialogs());
        var failed = await failing.OpenLocationAsync(dir);
        Assert.False(failed.Ok);
        Assert.Contains("xdg-open", failed.Message);
    }

    /// <summary>
    /// Without a window the choose dialogs answer "nothing chosen": the UI keeps its text field.
    /// </summary>
    [Fact]
    public async Task DialogsWithoutWindowChooseNothing()
    {
        var actions = new UnixFileActions(Linux(Env()), new FakeRunner(new ProcessResult(true, 0, "")), new WindowDialogs());
        Assert.Null(await actions.ChooseAsync(PathChoice.Folder, "/tmp"));
        Assert.Null(await actions.ChooseAsync(PathChoice.SaveFile, null));
    }
}
