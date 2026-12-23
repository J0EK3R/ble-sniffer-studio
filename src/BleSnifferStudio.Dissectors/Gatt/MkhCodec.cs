// Meaning of the messages of the ASCII hub protocol (command table and field layouts).
//
// Everything here is written from the protocol documentation. A command whose layout the documentation marks as
// derived (not seen on a real hub) is reported as such; unknown commands and malformed payloads are shown as raw text
// instead of a guess.

using System.Globalization;
using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// One decoded value of a message.
/// </summary>
/// <param name="Label">Label in the tree.</param>
/// <param name="Abbrev">Field name suffix after <c>mkh.</c>.</param>
/// <param name="Value">Typed value.</param>
/// <param name="Display">Text shown.</param>
public sealed record MkhField(string Label, string Abbrev, FieldValue Value, string Display);

/// <summary>
/// A decoded message.
/// </summary>
/// <param name="Name">Name of the command or answer.</param>
/// <param name="Summary">One line description with the values.</param>
/// <param name="Command">The command characters (one for controller messages, two for hub messages).</param>
/// <param name="Payload">Payload text.</param>
/// <param name="Fields">Decoded values.</param>
/// <param name="Problem">What is wrong with the message (length field, payload layout), or null.</param>
/// <param name="Derived">True when the documentation marks the layout of this command as derived, not verified on a hub.</param>
public sealed record MkhMessage(string Name, string Summary, string Command, string Payload, IReadOnlyList<MkhField> Fields, string? Problem, bool Derived);

/// <summary>
/// Decoder of one message text.
/// </summary>
public static class MkhCodec
{
    private const string Ports = "ABCDEF";

    // Commands (controller) and answers (hub) whose layout the documentation derived without a hub capture.
    // The limits answer is documented for the 6 port hub (108 characters); the 4 port layout (72 characters) is derived from it.
    private static bool IsHub4Limits(string command, int payloadLength) => command == "7B" && payloadLength == 72;

    private static readonly HashSet<string> DerivedCommands = ["2", "5", "9", "a", "b", "D", "72", "75", "79", "7a", "7b", "7D"];

    private static readonly Dictionary<string, string> RequestNames = new()
    {
        ["1"] = "Handshake", ["2"] = "Disconnect request", ["3"] = "Move to position", ["4"] = "Set speed", ["5"] = "Write configuration",
        ["6"] = "Read configuration", ["8"] = "Reset position counter", ["9"] = "Set limits", ["a"] = "Write position value",
        ["A"] = "Read position", ["b"] = "Set motor strength", ["B"] = "Read limits", ["C"] = "Read motor status",
        ["D"] = "Firmware update mode", ["E"] = "Read version", ["F"] = "Set stall protection",
    };

    /// <summary>
    /// Decodes <paramref name="text"/> (a complete message from <c>T</c> to <c>W</c>).
    /// </summary>
    /// <param name="text">The message.</param>
    /// <param name="fromHub">True for hub messages (two character command).</param>
    public static MkhMessage Decode(string text, bool fromHub)
    {
        var commandLength = fromHub ? 2 : 1;
        var length = Convert.ToInt32(text.Substring(1, 2), 16);
        var command = text.Substring(3, commandLength);
        var payload = text[(3 + commandLength)..^1];
        var fields = new List<MkhField>
        {
            new("Length", "length", FieldValue.OfUInt((ulong)length), length.ToString(CultureInfo.InvariantCulture) + " payload characters"),
            new("Command", "cmd", FieldValue.OfText(command), command),
            new("Payload", "payload", FieldValue.OfText(payload), payload.Length == 0 ? "(empty)" : payload),
        };
        var problem = payload.Length == length ? null : $"length field says {length} characters, the payload has {payload.Length}";
        var name = fromHub ? AnswerName(command) : RequestNames.GetValueOrDefault(command, $"Unknown command '{command}'");
        var summary = name;
        if (problem is null)
        {
            var (detail, error) = fromHub ? Answer(command, payload, fields) : Request(command, payload, fields);
            problem = error;
            summary = detail is null ? name : $"{name}: {detail}";
        }

        return new MkhMessage(name, summary, command, payload, fields, problem, DerivedCommands.Contains(command) || IsHub4Limits(command, payload.Length));
    }

    private static string AnswerName(string command) =>
        command == "73" ? "Position move notification" : command == "74" ? "Speed output notification" : command.Length == 2 && RequestNames.TryGetValue(command[1..], out var request) ? "Answer to " + request : $"Unknown answer '{command}'";

    // ------------------------------------------------------------------ controller messages

    private static (string? Detail, string? Error) Request(string command, string payload, List<MkhField> f)
    {
        switch (command)
        {
            case "1":
                return Fixed(payload, 4, () => $"constant {payload}");
            case "4":
                return Speed(payload, f);
            case "3":
                return Position(payload, f);
            case "8" or "A" or "C":
                return command == "C" ? Fixed(payload, 0, () => null) : MaskOnly(payload, f);
            case "9":
                return Limits(payload, f);
            case "a":
                return WriteValue(payload, f);
            case "b":
                return Percent(payload, f);
            case "F":
                return Fixed(payload, 1, () => payload == "1" ? "stall protection on" : payload == "0" ? "stall protection off" : $"value {payload}");
            case "2" or "6" or "B" or "D" or "E":
                return Fixed(payload, 0, () => null);
            case "5":
                return Fixed(payload, 21, () => $"configuration {payload}");
            default:
                return (null, null);
        }
    }

    // ------------------------------------------------------------------ hub messages

    private static (string? Detail, string? Error) Answer(string command, string payload, List<MkhField> f)
    {
        switch (command)
        {
            case "71":
                return Fixed(payload, 1, () => $"device type {payload}");
            case "72" or "75":
                return Fixed(payload, 0, () => null);
            case "73" or "74":
                return Stopped(command == "73", payload, f);
            case "76":
                return (payload.Length == 0 ? "no configuration" : $"configuration {payload}", null);
            case "78":
                return MaskOnly(payload, f);
            case "79":
                return Fixed(payload, 2, () => payload);
            case "7a":
                return Fixed(payload, 1, () => $"port digit {payload}");
            case "7A":
                return PositionAnswer(payload, f);
            case "7b":
                return Fixed(payload, 1, () => payload);
            case "7B":
                return LimitsAnswer(payload, f);
            case "7C":
                return MotorStatus(payload, f);
            case "7D":
                return Fixed(payload, 0, () => null);
            case "7E":
                return Version(payload, f);
            case "7F":
                return Fixed(payload, 1, () => "stall protection " + payload);
            default:
                return (null, null);
        }
    }

    // ------------------------------------------------------------------ layouts

    private static (string?, string?) Fixed(string payload, int length, Func<string?> detail) =>
        payload.Length == length ? (detail(), null) : (null, $"payload has {payload.Length} characters, {length} expected");

    // Command 4: per port a flag digit and a sign-magnitude speed (bit 15 set = reverse).
    private static (string?, string?) Speed(string payload, List<MkhField> f)
    {
        if (payload.Length is not (20 or 30))
        {
            return (null, $"payload has {payload.Length} characters, 20 (4 ports) or 30 (6 ports) expected");
        }

        var parts = new List<string>();
        for (var i = 0; i < payload.Length / 5; i++)
        {
            var flag = payload[i * 5];
            var raw = Hex(payload, i * 5 + 1, 4);
            var value = (raw & 0x8000) != 0 ? -(raw & 0x7FFF) : raw;
            var text = SpeedText(value);
            f.Add(new MkhField($"Port {Ports[i]} speed", "speed." + char.ToLowerInvariant(Ports[i]), FieldValue.OfInt(value), $"{text} (flag digit {flag})"));
            parts.Add($"{Ports[i]} {text}");
        }

        return (parts.All(p => p.EndsWith("stop", StringComparison.Ordinal)) ? "all ports stop" : string.Join(", ", parts.Where(p => !p.EndsWith("stop", StringComparison.Ordinal))), null);
    }

    private static string SpeedText(int value) =>
        value == 0 ? "stop" : $"{(value > 0 ? "forward" : "reverse")} {Math.Abs(value) * 100 / 0x7FFF}%";

    // Command 3: per port a speed field (bit 15 set = target is positive) and an 8 digit target magnitude; 8000 + zeros = idle.
    private static (string?, string?) Position(string payload, List<MkhField> f)
    {
        if (payload.Length is not (48 or 72))
        {
            return (null, $"payload has {payload.Length} characters, 48 (4 ports) or 72 (6 ports) expected");
        }

        var parts = new List<string>();
        for (var i = 0; i < payload.Length / 12; i++)
        {
            var speed = Hex(payload, i * 12, 4);
            var magnitude = Hex(payload, i * 12 + 4, 8);
            if (speed == 0x8000 && magnitude == 0)
            {
                f.Add(new MkhField($"Port {Ports[i]} target", "target." + char.ToLowerInvariant(Ports[i]), default, "idle"));
                continue;
            }

            var target = (speed & 0x8000) != 0 ? magnitude : -magnitude;
            var text = $"{target:+0;-0;0} at speed {(speed & 0x7FFF) * 100 / 0x7FFF}%";
            f.Add(new MkhField($"Port {Ports[i]} target", "target." + char.ToLowerInvariant(Ports[i]), FieldValue.OfInt(target), text));
            parts.Add($"{Ports[i]} to {text}");
        }

        return (parts.Count == 0 ? "all ports idle" : string.Join(", ", parts), null);
    }

    private static (string?, string?) MaskOnly(string payload, List<MkhField> f)
    {
        if (payload.Length != 2 || !IsHex(payload))
        {
            return (null, $"payload '{payload}' is not a 2 digit port mask");
        }

        return (AddMask(f, "Port mask", payload), null);
    }

    // Command 9: mask, then upper and lower limit as sign + 8 hex digits.
    private static (string?, string?) Limits(string payload, List<MkhField> f)
    {
        if (payload.Length != 20 || !IsHex(payload[..2]) || !Signed(payload, 2, out var upper) || !Signed(payload, 11, out var lower))
        {
            return (null, "payload is not mask + sign + 8 digits + sign + 8 digits");
        }

        var mask = AddMask(f, "Port mask", payload[..2]);
        f.Add(new MkhField("Upper limit", "limit.upper", FieldValue.OfInt(upper), $"{upper:+0;-0;0}"));
        f.Add(new MkhField("Lower limit", "limit.lower", FieldValue.OfInt(lower), $"{lower:+0;-0;0}"));
        return ($"{mask} upper {upper:+0;-0;0}, lower {lower:+0;-0;0}", null);
    }

    // Command a: mask, sign and 8 hex digits.
    private static (string?, string?) WriteValue(string payload, List<MkhField> f)
    {
        if (payload.Length != 11 || !IsHex(payload[..2]) || !Signed(payload, 2, out var value))
        {
            return (null, "payload is not mask + sign + 8 digits");
        }

        var mask = AddMask(f, "Port mask", payload[..2]);
        f.Add(new MkhField("Value", "value", FieldValue.OfInt(value), $"{value:+0;-0;0}"));
        return ($"{mask} value {value:+0;-0;0}", null);
    }

    // Command b: strength in percent as 2 hex digits.
    private static (string?, string?) Percent(string payload, List<MkhField> f)
    {
        if (payload.Length != 2 || !IsHex(payload))
        {
            return (null, "payload is not 2 hex digits");
        }

        var value = Hex(payload, 0, 2);
        f.Add(new MkhField("Strength", "strength", FieldValue.OfUInt((ulong)value), $"{value}%"));
        return ($"{value}%", null);
    }

    // Answers 73 / 74: 00 means "move finished" (73 only), otherwise the port mask the hub stopped.
    private static (string?, string?) Stopped(bool position, string payload, List<MkhField> f)
    {
        if (payload.Length != 2 || !IsHex(payload))
        {
            return (null, "payload is not a 2 digit port mask");
        }

        if (position && payload == "00")
        {
            return ("position move finished (no port named)", null);
        }

        return ($"{AddMask(f, "Port mask", payload)} stopped by the hub", null);
    }

    // Answer 7C: mask, a set bit means the port has no usable motor.
    private static (string?, string?) MotorStatus(string payload, List<MkhField> f)
    {
        if (payload.Length != 2 || !IsHex(payload))
        {
            return (null, "payload is not a 2 digit port mask");
        }

        var ports = AddMask(f, "Ports without motor", payload);
        return (Hex(payload, 0, 2) == 0 ? "all ports have a motor" : $"no motor on {ports}", null);
    }

    // Answer 7A: port digit (1 = A), sign, 8 hex digits.
    private static (string?, string?) PositionAnswer(string payload, List<MkhField> f)
    {
        if (payload.Length != 10 || payload[0] is < '1' or > '6' || !Signed(payload, 1, out var value))
        {
            return (null, "payload is not port digit + sign + 8 digits");
        }

        var port = Ports[payload[0] - '1'];
        f.Add(new MkhField("Port", "port", FieldValue.OfText(port.ToString()), port.ToString()));
        f.Add(new MkhField("Position", "position", FieldValue.OfInt(value), $"{value:+0;-0;0}"));
        return ($"port {port} at {value:+0;-0;0}", null);
    }

    // Answer 7B: per port maximum then minimum (items of sign + 8 hex digits).
    private static (string?, string?) LimitsAnswer(string payload, List<MkhField> f)
    {
        if (payload.Length is not (72 or 108))
        {
            return (null, $"payload has {payload.Length} characters, 72 (4 ports) or 108 (6 ports) expected");
        }

        var parts = new List<string>();
        for (var i = 0; i < payload.Length / 18; i++)
        {
            if (!Signed(payload, i * 18, out var max) || !Signed(payload, i * 18 + 9, out var min))
            {
                return (null, "limit items are not sign + 8 digits");
            }

            var letter = char.ToLowerInvariant(Ports[i]);
            f.Add(new MkhField($"Port {Ports[i]} maximum", $"limit.max.{letter}", FieldValue.OfInt(max), $"{max:+0;-0;0}"));
            f.Add(new MkhField($"Port {Ports[i]} minimum", $"limit.min.{letter}", FieldValue.OfInt(min), $"{min:+0;-0;0}"));
            parts.Add($"{Ports[i]} {max:+0;-0;0}/{min:+0;-0;0}");
        }

        return (string.Join(", ", parts), null);
    }

    // Answer 7E: hardware digit, software digit and a decimal edition of 4 digits.
    private static (string?, string?) Version(string payload, List<MkhField> f)
    {
        if (payload.Length != 6 || !payload.All(char.IsAsciiDigit))
        {
            return (null, "payload is not 6 decimal digits");
        }

        var hardware = payload[0] - '0';
        var edition = int.Parse(payload.AsSpan(2), CultureInfo.InvariantCulture);
        var display = $"V{edition / 100 + 1}.{edition / 10 % 10}.{edition % 10}";
        f.Add(new MkhField("Hardware", "version.hardware", FieldValue.OfUInt((ulong)hardware), $"H{hardware}.0"));
        f.Add(new MkhField("Edition", "version.edition", FieldValue.OfUInt((ulong)edition), edition.ToString(CultureInfo.InvariantCulture)));
        f.Add(new MkhField("Version", "version", FieldValue.OfText(display), display));
        return ($"H{hardware}.0 {display}", null);
    }

    // ------------------------------------------------------------------ helpers

    // Adds the port mask and returns the port letters of the set bits.
    private static string AddMask(List<MkhField> f, string label, string hex2)
    {
        var mask = Hex(hex2, 0, 2);
        var letters = string.Concat(Ports.Where((_, i) => (mask & (1 << i)) != 0));
        f.Add(new MkhField(label, "mask", FieldValue.OfUInt((ulong)mask), $"0x{mask:X2} ({(letters.Length == 0 ? "none" : letters)})"));
        return letters.Length == 0 ? "no port" : letters.Length == 1 ? $"port {letters}" : $"ports {letters}";
    }

    private static bool IsHex(string text) => text.All(Uri.IsHexDigit);

    private static int Hex(string text, int start, int count) => int.Parse(text.AsSpan(start, count), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    // Sign character followed by 8 hex digits at <paramref name="start"/>.
    private static bool Signed(string text, int start, out long value)
    {
        value = 0;
        if (start + 9 > text.Length || text[start] is not ('+' or '-') || !IsHex(text.Substring(start + 1, 8)))
        {
            return false;
        }

        value = long.Parse(text.AsSpan(start + 1, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        value = text[start] == '-' ? -value : value;
        return true;
    }

    /// <summary>
    /// Names of the fields <see cref="Decode"/> can add, without the <c>mkh.</c> prefix.
    /// </summary>
    public static IEnumerable<string> FieldNames()
    {
        foreach (var name in new[] { "length", "cmd", "payload", "mask", "port", "position", "value", "strength", "version", "version.hardware", "version.edition",
                     "limit.upper", "limit.lower", "text", "messages" })
        {
            yield return name;
        }

        for (var i = 0; i < Ports.Length; i++)
        {
            var letter = char.ToLowerInvariant(Ports[i]);
            yield return "speed." + letter;
            yield return "target." + letter;
            yield return "limit.max." + letter;
            yield return "limit.min." + letter;
        }
    }
}
