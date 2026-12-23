// Dry run of scripts/install-linux.sh into a temp root (--dest-root): nothing of the real system is touched.

using System.Diagnostics;
using Xunit;

namespace BleSnifferStudio.App.Desktop.Tests;

public sealed class InstallScriptTests : IDisposable
{
    private readonly string _work = Path.Combine(Path.GetTempPath(), "bss-install-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_work))
        {
            Directory.Delete(_work, true);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "BleSnifferStudio.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("solution file not found");
    }

    // Lays out a tarball like the one publish-linux.sh makes (the program is a stand-in script) and returns its directory.
    private string Tarball()
    {
        var root = RepoRoot();
        var dir = Path.Combine(_work, "tarball");
        Directory.CreateDirectory(Path.Combine(dir, "packaging"));
        var exe = Path.Combine(dir, "ble-sniffer-studio");
        File.WriteAllText(exe, "#!/bin/sh\necho 9.9.9\n");
        if (!OperatingSystem.IsWindows()) // the tests are skipped there; the guard satisfies the platform analyzer
        {
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        File.WriteAllText(Path.Combine(dir, "lib.dll"), "x");
        File.WriteAllText(Path.Combine(dir, "README-raspberry-pi.md"), "docs");
        File.Copy(Path.Combine(root, "scripts", "install-linux.sh"), Path.Combine(dir, "install-linux.sh"));
        foreach (var file in new[] { "ble-sniffer-studio.service", "99-ble-sniffer.rules" })
        {
            File.Copy(Path.Combine(root, "packaging", "linux", file), Path.Combine(dir, "packaging", file));
        }

        return dir;
    }

    // Runs the script from the tarball directory; returns exit code and output.
    private static (int Code, string Output) Run(string tarball, params string[] args)
    {
        var start = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = tarball };
        start.ArgumentList.Add(Path.Combine(tarball, "install-linux.sh"));
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, output.Result + error.Result);
    }

    /// <summary>
    /// An install puts the program, the link, the unit and the rule below the root; the unit listens on the LAN by default and the installer says so.
    /// </summary>
    [Fact]
    public void InstallCreatesTheFilesAndAnnouncesTheListener()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "needs /bin/sh");
        var root = Path.Combine(_work, "root");
        var (code, output) = Run(Tarball(), "--dest-root", root);
        Assert.True(code == 0, output);
        Assert.True(File.Exists(Path.Combine(root, "opt/ble-sniffer-studio/ble-sniffer-studio")));
        Assert.True(File.Exists(Path.Combine(root, "opt/ble-sniffer-studio/lib.dll")));
        Assert.False(File.Exists(Path.Combine(root, "opt/ble-sniffer-studio/install-linux.sh")));
        Assert.Equal("/opt/ble-sniffer-studio/ble-sniffer-studio", new FileInfo(Path.Combine(root, "usr/local/bin/ble-sniffer-studio")).LinkTarget);
        Assert.Contains("ExecStart=/opt/ble-sniffer-studio/ble-sniffer-studio --mcp-host 0.0.0.0", File.ReadAllText(Path.Combine(root, "etc/systemd/system/ble-sniffer-studio.service")));
        Assert.Contains("ID_MM_DEVICE_IGNORE", File.ReadAllText(Path.Combine(root, "etc/udev/rules.d/99-ble-sniffer.rules")));
        Assert.Contains("ALL interfaces", output);
        Assert.Contains("9.9.9", output);
    }

    /// <summary>
    /// --no-lan and --prefix change the unit and the installer says the listener stays on this machine.
    /// </summary>
    [Fact]
    public void NoLanKeepsTheListenerOnLoopback()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "needs /bin/sh");
        var root = Path.Combine(_work, "root");
        var (code, output) = Run(Tarball(), "--dest-root", root, "--no-lan", "--prefix", "/srv/bss");
        Assert.True(code == 0, output);
        Assert.Contains("ExecStart=/srv/bss/ble-sniffer-studio --mcp-host 127.0.0.1", File.ReadAllText(Path.Combine(root, "etc/systemd/system/ble-sniffer-studio.service")));
        Assert.Contains("127.0.0.1 only", output);
    }

    /// <summary>
    /// The uninstall removes what the install created and nothing else.
    /// </summary>
    [Fact]
    public void UninstallRemovesOnlyWhatWasInstalled()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "needs /bin/sh");
        var root = Path.Combine(_work, "root");
        var tarball = Tarball();
        Assert.Equal(0, Run(tarball, "--dest-root", root).Code);
        var foreign = Path.Combine(root, "etc/systemd/system/other.service");
        File.WriteAllText(foreign, "keep");
        var foreignDir = Path.Combine(root, "opt/other");
        Directory.CreateDirectory(foreignDir);

        var (code, output) = Run(tarball, "--dest-root", root, "--uninstall");
        Assert.True(code == 0, output);
        Assert.False(Directory.Exists(Path.Combine(root, "opt/ble-sniffer-studio")));
        Assert.False(File.Exists(Path.Combine(root, "etc/systemd/system/ble-sniffer-studio.service")));
        Assert.False(File.Exists(Path.Combine(root, "etc/udev/rules.d/99-ble-sniffer.rules")));
        Assert.Null(new FileInfo(Path.Combine(root, "usr/local/bin/ble-sniffer-studio")).LinkTarget);
        Assert.True(File.Exists(foreign));
        Assert.True(Directory.Exists(foreignDir));
    }

    /// <summary>
    /// A program directory that this script did not create is not deleted by the uninstall.
    /// </summary>
    [Fact]
    public void UninstallLeavesAForeignProgramDirectory()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "needs /bin/sh");
        var root = Path.Combine(_work, "root");
        var mine = Path.Combine(root, "opt/ble-sniffer-studio");
        Directory.CreateDirectory(mine);
        File.WriteAllText(Path.Combine(mine, "precious"), "x");
        Assert.Equal(0, Run(Tarball(), "--dest-root", root, "--uninstall").Code);
        Assert.True(File.Exists(Path.Combine(mine, "precious")));
    }

    /// <summary>
    /// Unknown options and a missing program fail with a message.
    /// </summary>
    [Fact]
    public void BadUsageFails()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "needs /bin/sh");
        var tarball = Tarball();
        Assert.NotEqual(0, Run(tarball, "--bogus").Code);
        File.Delete(Path.Combine(tarball, "ble-sniffer-studio"));
        var (code, output) = Run(tarball, "--dest-root", Path.Combine(_work, "r2"));
        Assert.NotEqual(0, code);
        Assert.Contains("not found", output);
    }
}
