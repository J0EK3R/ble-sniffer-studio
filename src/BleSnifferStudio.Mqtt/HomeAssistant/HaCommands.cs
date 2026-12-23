// Commands from Home Assistant: strict parsing of the three command topics and execution through IHaControl.

using System.Text;
using System.Text.Json.Nodes;
using BleSnifferStudio.Model;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Mqtt.HomeAssistant;

/// <summary>
/// What a command asks for.
/// </summary>
internal enum HaCommandKind
{
    /// <summary>Start (<c>ON</c>) or stop (<c>OFF</c>) the capture.</summary>
    Capture,

    /// <summary>Start (<c>ON</c>) or stop (<c>OFF</c>) a recording.</summary>
    Record,

    /// <summary>Set (or, empty, clear) the name of the next recording.</summary>
    RecordName,
}

/// <summary>
/// An accepted command.
/// </summary>
/// <param name="Kind">The command.</param>
/// <param name="On">For capture and record: true = ON.</param>
/// <param name="Dongle">Capture of one dongle (several dongles only), else null.</param>
/// <param name="Name">For a recording name: the name, empty = automatic.</param>
internal sealed record HaCommand(HaCommandKind Kind, bool On, string? Dongle, string Name)
{
    /// <summary>
    /// Name of the command in the result message.
    /// </summary>
    public string Label => Kind switch { HaCommandKind.Capture => "capture", HaCommandKind.Record => "record", _ => "record_name" };
}

/// <summary>
/// Accepts or rejects a received message. Everything that is not exactly what the entities send is rejected.
/// </summary>
internal static class HaCommandParser
{
    private static readonly UTF8Encoding Strict = new(false, true); // throws on invalid UTF-8

    /// <summary>
    /// Parses a message received on a command topic.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="id">Names of the command topics of this application.</param>
    /// <param name="command">The command when accepted.</param>
    /// <param name="reason">Why it was rejected (short text for the log), or null.</param>
    /// <returns>True when the message is a valid command.</returns>
    public static bool TryParse(MqttInbound message, HaIdentity id, out HaCommand? command, out string? reason)
    {
        command = null;
        reason = Check(message, id, out var text, out var topic);
        if (reason is not null)
        {
            return false;
        }

        switch (topic)
        {
            case var t when t == id.CaptureSetTopic:
                command = OnOff(HaCommandKind.Capture, text!, null);
                break;
            case var t when t == id.RecordSetTopic:
                command = OnOff(HaCommandKind.Record, text!, null);
                break;
            case var t when t == id.RecordNameSetTopic:
                command = text!.Length == 0 || HaStatus.IsValidName(text) ? new HaCommand(HaCommandKind.RecordName, false, null, text) : null;
                break;
            default:
                command = DongleCapture(message.Topic, text!, id);
                break;
        }

        reason = command is null ? "the payload is not valid for this topic" : null;
        return command is not null;
    }

    // Retained, oversize and malformed messages are rejected before the topic is even looked at.
    private static string? Check(MqttInbound message, HaIdentity id, out string? text, out string topic)
    {
        (text, topic) = (null, message.Topic);
        if (message.Retain)
        {
            return "retained message (stored, not a live command)";
        }

        if (message.Oversize || message.Payload.Length > MqttInbound.MaxInboundBytes)
        {
            return "payload too long";
        }

        try
        {
            text = Strict.GetString(message.Payload);
        }
        catch (ArgumentException)
        {
            return "payload is not valid UTF-8";
        }

        if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
        {
            return "payload has leading or trailing whitespace";
        }

        return null;
    }

    // ON / OFF, case sensitive and exact.
    private static HaCommand? OnOff(HaCommandKind kind, string text, string? dongle) => text switch
    {
        "ON" => new HaCommand(kind, true, dongle, ""),
        "OFF" => new HaCommand(kind, false, dongle, ""),
        _ => null,
    };

    // "<base>/ha/<dongle id>/capture/set" with a configured dongle id.
    private static HaCommand? DongleCapture(string topic, string text, HaIdentity id)
    {
        foreach (var dongle in id.DongleIds)
        {
            if (topic == id.DongleCaptureSetTopic(dongle))
            {
                return OnOff(HaCommandKind.Capture, text, dongle);
            }
        }

        return null;
    }
}

/// <summary>
/// Outcome of one executed command.
/// </summary>
/// <param name="Command">The command.</param>
/// <param name="Error">Null when it worked, else the text for the user (no local path).</param>
internal sealed record HaCommandResult(HaCommand Command, string? Error)
{
    /// <summary>
    /// The JSON of the result topic: <c>{"command":"capture","ok":true}</c>, with <c>dongle</c> and <c>error</c> when they apply.
    /// </summary>
    public string ToJson()
    {
        var json = new JsonObject { ["command"] = Command.Label };
        if (Command.Dongle is not null)
        {
            json["dongle"] = Command.Dongle;
        }

        json["ok"] = Error is null;
        if (Error is not null)
        {
            json["error"] = Error;
        }

        return Json.Dumps(json);
    }
}

/// <summary>
/// The name typed into the recording name entity: kept in memory only, used by the next recording started from Home Assistant.
/// </summary>
internal sealed class HaPendingName
{
    private volatile string _value = "";

    /// <summary>The pending name; empty = automatic name.</summary>
    public string Value => _value;

    /// <summary>Sets the pending name (already validated).</summary>
    public void Set(string name) => _value = name;
}

/// <summary>
/// Runs accepted commands against <see cref="IHaControl"/>. Each call is limited by a timeout, and every failure becomes a
/// result message: a command can neither throw nor block longer than the timeout.
/// </summary>
internal sealed class HaCommandExecutor(IHaControl control, HaPendingName pending, TimeSpan timeout, IClock clock, ILogger log)
{
    /// <summary>
    /// Executes one command.
    /// </summary>
    public async Task<HaCommandResult> ExecuteAsync(HaCommand command, CancellationToken ct)
    {
        try
        {
            await RunAsync(command, ct).WaitAsync(timeout, ct); // WaitAsync also frees us from a call that ignores its token
            return new HaCommandResult(command, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // the session ended
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            return new HaCommandResult(command, $"timed out after {timeout.TotalSeconds:0} s");
        }
        catch (HaControlException ex)
        {
            return new HaCommandResult(command, ex.Message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.LogWarning(ex, "Home Assistant command {Command} failed", command.Label);
            return new HaCommandResult(command, "internal error");
        }
    }

    // The call behind a command, with its own timeout token.
    private async Task RunAsync(HaCommand command, CancellationToken ct)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(timeout);
        switch (command)
        {
            case { Kind: HaCommandKind.Capture, On: true }:
                await control.StartAsync(command.Dongle, limited.Token);
                break;
            case { Kind: HaCommandKind.Capture }:
                await control.StopAsync(command.Dongle, limited.Token);
                break;
            case { Kind: HaCommandKind.Record, On: true }:
                await StartRecordingAsync(limited.Token);
                break;
            case { Kind: HaCommandKind.Record }:
                await control.RecordStopAsync(limited.Token);
                break;
            default:
                pending.Set(command.Name); // only remembered: no engine call
                break;
        }
    }

    // The pending name, or ha-<UTC date>-<time>; a name that was used is forgotten.
    private async Task StartRecordingAsync(CancellationToken ct)
    {
        var name = pending.Value;
        if (name.Length == 0)
        {
            name = $"ha-{DateTime.UnixEpoch.AddTicks(clock.NowUs() * 10):yyyyMMdd-HHmmss}";
        }

        await control.RecordStartAsync(name, ct);
        if (pending.Value == name)
        {
            pending.Set("");
        }
    }
}
