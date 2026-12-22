// Entry point of the headless executable ble-sniffer-studio.

using System.Collections;
using System.Runtime.InteropServices;
using BleSnifferStudio.Cli;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; // let the application shut down in order
    stop.Cancel();
};
// SIGTERM (service managers, docker stop) takes the same orderly path as Ctrl+C
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
{
    ctx.Cancel = true;
    stop.Cancel();
});

var env = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
    .ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "");
return await CliRunner.RunAsync(args, env, Console.Out, Console.Error, stop.Token);
