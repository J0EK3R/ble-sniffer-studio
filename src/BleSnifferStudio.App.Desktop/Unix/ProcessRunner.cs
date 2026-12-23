// Starts the command lines of the platform commands without a shell.

using System.ComponentModel;
using System.Diagnostics;

namespace BleSnifferStudio.App.Desktop.Unix;

/// <summary>
/// How a started program ended.
/// </summary>
/// <param name="Started">False when the program could not be started (missing, not executable).</param>
/// <param name="ExitCode">Exit code; 0 while the program still ran after the wait (file managers and clipboard owners stay alive).</param>
/// <param name="Error">Standard error text or the reason it could not be started.</param>
public sealed record ProcessResult(bool Started, int ExitCode, string Error)
{
    /// <summary>
    /// The program started and did not report a failure.
    /// </summary>
    public bool Succeeded => Started && ExitCode == 0;
}

/// <summary>
/// Runs a <see cref="ProcessCall"/>; a fake in the tests.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// Starts the call and waits up to <paramref name="wait"/> for it to end.
    /// </summary>
    /// <param name="call">What to start.</param>
    /// <param name="wait">Longest wait; a program that is still running after it counts as started (it is left running).</param>
    Task<ProcessResult> RunAsync(ProcessCall call, TimeSpan wait);
}

/// <summary>
/// <see cref="IProcessRunner"/> over <see cref="Process"/>: arguments go through <see cref="ProcessStartInfo.ArgumentList"/>, no shell is involved.
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    /// <inheritdoc />
    public async Task<ProcessResult> RunAsync(ProcessCall call, TimeSpan wait)
    {
        var start = new ProcessStartInfo(call.File)
        {
            UseShellExecute = false,
            RedirectStandardInput = call.Stdin is not null,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var argument in call.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return new ProcessResult(false, -1, call.File + " could not be started.");
            }

            if (call.Stdin is not null)
            {
                await process.StandardInput.WriteAsync(call.Stdin);
                process.StandardInput.Close(); // the tool copies once its input ends
            }

            // pipes must be drained or a chatty program blocks; the output itself is not needed
            _ = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(wait);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                return new ProcessResult(true, 0, ""); // still running: a file manager or the owner of the clipboard
            }

            return new ProcessResult(true, process.ExitCode, (await error).Trim());
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new ProcessResult(false, -1, ex.Message);
        }
    }
}
