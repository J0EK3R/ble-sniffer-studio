// Attribute Protocol (Core Spec Vol 3 Part F): every operation with its parameters as typed fields.
//
// Handles are shown with the attribute they refer to when the ingest analysis could resolve them (a discovery was
// captured, an earlier connection to the same device taught the map, or the traffic pattern allowed a guess).
// Responses name the request they answer. Values are decoded for a few well known characteristics and offered to the
// "att.value" table keyed by the characteristic UUID, which is where device protocol dissectors plug in later.

using System.Globalization;
using System.Text;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Dissects ATT PDUs.
/// </summary>
internal sealed class AttDissector : IDissector
{
    /// <inheritdoc />
    public DissectorInfo Info { get; } = new("ble.att", "Attribute Protocol");

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var c = input.Cursor(tree);
        var info = input.Context.Link?.Att;
        tree.AddProtocol("att");
        tree.Begin("Attribute Protocol", "att", default, null, c.RangeAt(0, input.Length));
        if (!c.U8("Opcode", "att.opcode", out var op, null, Fmt.Hex, show: false))
        {
            tree.Truncated("empty ATT PDU");
            tree.End();
            return DissectResult.Done;
        }

        var name = BleNames.AttOpcode(op) ?? $"opcode 0x{op:X2}";
        tree.Begin("Opcode", "att.opcode", FieldValue.OfUInt(op), $"{name} (0x{op:X2})", c.RangeAt(0, 1));
        c.Bits("Authentication Signature", "att.opcode.signature", 0, 0x80, op);
        c.Bits("Command", "att.opcode.command", 0, 0x40, op);
        c.Bits("Method", "att.opcode.method", 0, 0x3F, op);
        tree.End();
        var summary = new StringBuilder("ATT ").Append(name);
        var ctx = new Ctx(tree, info, input);
        var next = Body(ref c, ctx, op, summary);
        if (c.Remaining > 0)
        {
            tree.Malformed($"{c.Remaining} unexpected byte(s) after the parameters", c.RestRange);
            c.Skip(c.Remaining);
        }

        Links(tree, info);
        tree.End();
        tree.SetSummary(summary.ToString());
        return new DissectResult(next);
    }

    // Everything the operations need besides the cursor.
    private sealed record Ctx(FieldTreeBuilder Tree, AttInfo? Info, DissectInput Input);

    // Notes about request / response matching.
    private static void Links(FieldTreeBuilder tree, AttInfo? info)
    {
        if (info is null)
        {
            return;
        }

        if (info.Request is { } request && info.RequestSeq > 0)
        {
            tree.Note(info.MatchUncertain
                ? $"match uncertain: probably the response to frame {info.RequestSeq} ({BleNames.AttOpcode(request.Opcode)}), but packets were missed since that request"
                : $"response to frame {info.RequestSeq} ({BleNames.AttOpcode(request.Opcode)})", info.MatchUncertain ? NodeFlags.Warning : NodeFlags.Info);
        }
        else if (info.Unmatched)
        {
            tree.Note("no matching request was captured for this response", NodeFlags.Warning);
        }

        if (info.PreviousUnanswered)
        {
            tree.Note("the previous request of this side got no response in the capture (a packet may have been missed)", NodeFlags.Warning);
        }
    }

    private static NextLayer? Body(ref Cursor c, Ctx x, byte op, StringBuilder summary)
    {
        var tree = x.Tree;
        switch (op)
        {
            case 0x01:
                Check(ref c, c.U8("Request Opcode", "att.error.request", out var failed, BleNames.AttOpcode), 1);
                Handle(ref c, x, "Handle", "att.handle", false, out var handleText);
                Check(ref c, c.U8("Error Code", "att.error", out var error, BleNames.AttError), 1);
                summary.Append($": {BleNames.AttError(error) ?? "error 0x" + error.ToString("X2")} ({BleNames.AttOpcode(failed) ?? "?"}, handle {handleText})");
                break;
            case 0x02 or 0x03:
                Check(ref c, c.U16(op == 0x02 ? "Client Rx MTU" : "Server Rx MTU", "att.mtu", out var mtu, null, Fmt.Dec), 2);
                summary.Append($" {mtu}");
                break;
            case 0x04:
                Range(ref c, x, summary, null);
                break;
            case 0x05:
                FindInformationResponse(ref c, x, summary);
                break;
            case 0x06:
                Range(ref c, x, summary, null);
                Check(ref c, c.ReadUuid(2, "Attribute Type", "att.type", out _), 2);
                if (c.Remaining > 0)
                {
                    c.Bytes(c.Remaining, "Attribute Value", "att.value", out _);
                }

                break;
            case 0x07:
                HandleRanges(ref c, x, summary, 4, "Handles Information");
                break;
            case 0x08 or 0x10:
                Range(ref c, x, summary, c.Remaining >= 4 ? c.Remaining - 4 : 0);
                break;
            case 0x09:
                ItemList(ref c, x, summary, false);
                break;
            case 0x11:
                ItemList(ref c, x, summary, true);
                break;
            case 0x0A:
                Handle(ref c, x, "Handle", "att.handle", true, out var readHandle);
                summary.Append($" {readHandle}");
                break;
            case 0x0C:
                Handle(ref c, x, "Handle", "att.handle", true, out var blobHandle);
                Check(ref c, c.U16("Offset", "att.offset", out _, null, Fmt.Dec), 2);
                summary.Append($" {blobHandle}");
                break;
            case 0x0B or 0x0D:
                return Value(ref c, x, summary);
            case 0x0E or 0x20:
                HandleList(ref c, x, summary);
                break;
            case 0x0F:
                if (c.Remaining > 0)
                {
                    c.Bytes(c.Remaining, "Set of Values", "att.values", out _);
                }

                break;
            case 0x21:
                VariableValues(ref c, tree, summary, false);
                break;
            case 0x23:
                VariableValues(ref c, tree, summary, true);
                break;
            case 0x12 or 0x52 or 0x1B or 0x1D:
                Handle(ref c, x, "Handle", "att.handle", true, out var target);
                summary.Append($" {target}");
                return Value(ref c, x, summary);
            case 0xD2:
                return SignedWrite(ref c, x, summary);
            case 0x16 or 0x17:
                Handle(ref c, x, "Handle", "att.handle", true, out var prepared);
                Check(ref c, c.U16("Offset", "att.offset", out _, null, Fmt.Dec), 2);
                summary.Append($" {prepared}");
                return Value(ref c, x, summary);
            case 0x18:
                Check(ref c, c.U8("Flags", "att.exec", out var flags, f => f == 0 ? "Cancel all prepared writes" : f == 1 ? "Write all pending prepared values" : null), 1);
                summary.Append(flags == 1 ? " (write)" : flags == 0 ? " (cancel)" : "");
                break;
            case 0x13 or 0x19 or 0x1E:
                break;
            default:
                if (c.Remaining > 0)
                {
                    c.Bytes(c.Remaining, "Parameters", "att.parameters", out _);
                }

                break;
        }

        return null;
    }

    // Reports a PDU that ends before a parameter.
    private static void Check(ref Cursor c, bool ok, int needed)
    {
        if (!ok)
        {
            c.Short("ATT parameter", needed);
        }
    }

    // A handle field with the attribute it names. Returns the handle text for the summary.
    private static ushort Handle(ref Cursor c, Ctx x, string label, string abbrev, bool resolve, out string text)
    {
        text = "?";
        var start = c.Position;
        if (!c.Read(2, out var raw))
        {
            c.Short(label, 2);
            return 0;
        }

        var handle = (ushort)raw;
        var attr = resolve || x.Info?.Request is null ? x.Info?.Attribute : null;
        if (attr is not null && attr.Handle != handle)
        {
            attr = null; // the annotation describes the first handle of the PDU only
        }

        text = $"0x{handle:X4}" + (attr is null ? "" : $" ({Describe(attr)})");
        var flags = attr?.Quality == AttrQuality.Inferred ? NodeFlags.Inferred : NodeFlags.None;
        if (attr is null)
        {
            x.Tree.Add(label, abbrev, FieldValue.OfUInt(handle), $"0x{handle:X4}", c.RangeAt(start, 2));
            return handle;
        }

        x.Tree.Begin(label, abbrev, FieldValue.OfUInt(handle), text, c.RangeAt(start, 2), flags);
        if (attr.Uuid is { } uuid)
        {
            x.Tree.Add("UUID", "gatt.uuid", FieldValue.OfUuid(uuid.ToString()), BleNames.Uuid(uuid) is { } n ? $"{n} ({uuid})" : uuid.ToString(), null, 0, NodeFlags.Generated);
        }

        if (attr.ServiceUuid is { } service)
        {
            x.Tree.Add("Service", "gatt.service", FieldValue.OfUuid(service.ToString()), BleNames.Uuid(service) is { } sn ? $"{sn} ({service})" : service.ToString(), null, 0, NodeFlags.Generated);
        }

        x.Tree.Add("Source", "gatt.quality", FieldValue.OfText(attr.Quality.ToString().ToLowerInvariant()), attr.Quality switch
        {
            AttrQuality.Discovered => "learned from a discovery captured in this connection",
            AttrQuality.Cached => "learned from an earlier connection to this device",
            _ => "guessed from the traffic",
        }, null, 0, NodeFlags.Generated | (attr.Quality == AttrQuality.Inferred ? NodeFlags.Inferred : NodeFlags.None));
        x.Tree.End();
        return handle;
    }

    // Short description of an attribute for a handle field.
    private static string Describe(AttributeRef a)
    {
        var uuid = a.Uuid is { } u ? (BleNames.Uuid(u) is { } n ? $"{u}: {n}" : u.ToString()) : null;
        var kind = a.Kind switch
        {
            AttrKind.Service => "service",
            AttrKind.CharacteristicDeclaration => "characteristic declaration",
            AttrKind.CharacteristicValue => "characteristic value",
            AttrKind.Descriptor => "descriptor",
            _ => "attribute",
        };
        var quality = a.Quality == AttrQuality.Discovered ? "" : $", {a.Quality.ToString().ToLowerInvariant()}";
        return uuid is null ? $"{kind}{quality}" : $"{uuid}{(a.Kind == AttrKind.CharacteristicValue ? "" : ", " + kind)}{quality}";
    }

    // Starting handle, ending handle and (for type requests) the attribute type.
    private static void Range(ref Cursor c, Ctx x, StringBuilder summary, int? typeLength)
    {
        var start = Handle(ref c, x, "Starting Handle", "att.start", false, out _);
        var end = Handle(ref c, x, "Ending Handle", "att.end", false, out _);
        summary.Append($" 0x{start:X4}-0x{end:X4}");
        if (typeLength is { } length)
        {
            if (c.ReadUuid(length, "Attribute Type", "att.type", out var type))
            {
                summary.Append(BleNames.Uuid(type) is { } n ? $" {n}" : $" {type}");
            }
            else
            {
                x.Tree.Malformed($"attribute type of {length} bytes is not a UUID", c.RestRange);
                c.Skip(c.Remaining);
            }
        }
    }

    private static void HandleRanges(ref Cursor c, Ctx x, StringBuilder summary, int size, string label)
    {
        var count = 0;
        while (c.Remaining >= size)
        {
            x.Tree.Begin(label, "att.range", default, null, c.RangeAt(c.Position, size));
            Handle(ref c, x, "Found Attribute Handle", "att.handle", false, out _);
            Handle(ref c, x, "Group End Handle", "att.end", false, out _);
            x.Tree.End();
            count++;
        }

        summary.Append($", {count} item(s)");
        if (c.Remaining > 0)
        {
            x.Tree.Malformed("incomplete list item", c.RestRange);
            c.Skip(c.Remaining);
        }
    }

    private static void FindInformationResponse(ref Cursor c, Ctx x, StringBuilder summary)
    {
        if (!c.U8("Format", "att.format", out var format, f => f == 1 ? "handles and 16-bit UUIDs" : f == 2 ? "handles and 128-bit UUIDs" : null))
        {
            c.Short("Find Information format", 1);
            return;
        }

        var size = format == 1 ? 2 : format == 2 ? 16 : 0;
        if (size == 0)
        {
            x.Tree.Malformed("unknown format", c.RangeAt(c.Position - 1, 1));
            return;
        }

        var count = 0;
        while (c.Remaining >= 2 + size)
        {
            x.Tree.Begin("Information Data", "att.info", default, null, c.RangeAt(c.Position, 2 + size));
            Handle(ref c, x, "Handle", "att.handle", false, out _);
            c.ReadUuid(size, "UUID", "att.uuid", out _);
            x.Tree.End();
            count++;
        }

        summary.Append($", {count} item(s)");
        if (c.Remaining > 0)
        {
            x.Tree.Malformed("incomplete list item", c.RestRange);
            c.Skip(c.Remaining);
        }
    }

    // Read By Type / Read By Group Type response: item length, then items. Characteristic declarations get their fields.
    private static void ItemList(ref Cursor c, Ctx x, StringBuilder summary, bool group)
    {
        if (!c.U8("Length", "att.itemlength", out var length, null, Fmt.Dec))
        {
            c.Short("item length", 1);
            return;
        }

        var requestType = x.Info is { MatchUncertain: false } ? x.Info.Request?.Type?.Short16 : null; // an uncertain match must not decide how the items are read
        var minimum = group ? 4 : 2;
        if (length < minimum)
        {
            x.Tree.Malformed($"item length {length} is too small", c.RangeAt(c.Position - 1, 1));
            return;
        }

        var count = 0;
        while (c.Remaining >= length)
        {
            x.Tree.Begin(group ? "Attribute Data (group)" : "Attribute Data", "att.item", default, null, c.RangeAt(c.Position, length));
            Handle(ref c, x, "Handle", "att.handle", false, out _);
            if (group)
            {
                Handle(ref c, x, "End Group Handle", "att.end", false, out _);
                c.ReadUuid(length - 4, "UUID", "att.uuid", out _);
            }
            else if (requestType == 0x2803 && length is 7 or 21)
            {
                Declaration(ref c, x, length - 5);
            }
            else if (length > 2)
            {
                c.Bytes(length - 2, "Value", "att.value", out _);
            }

            x.Tree.End();
            count++;
        }

        summary.Append($", {count} item(s)");
        if (c.Remaining > 0)
        {
            x.Tree.Malformed("incomplete list item", c.RestRange);
            c.Skip(c.Remaining);
        }
    }

    // Value of a characteristic declaration: properties, value handle, UUID.
    private static void Declaration(ref Cursor c, Ctx x, int uuidSize)
    {
        c.U8("Properties", "att.properties", out var props, null, Fmt.Hex, show: false);
        var at = c.Position - 1;
        x.Tree.Begin("Characteristic Properties", "att.properties", FieldValue.OfUInt(props), $"{BleNames.CharacteristicProperties(props)} (0x{props:X2})", c.RangeAt(at, 1));
        string[] names = ["Broadcast", "Read", "Write Without Response", "Write", "Notify", "Indicate", "Signed Write", "Extended Properties"];
        for (var bit = 0; bit < 8; bit++)
        {
            if ((props & (1 << bit)) != 0)
            {
                c.Bits(names[bit], "att.properties." + names[bit].ToLowerInvariant().Replace(' ', '_'), at, 1 << bit, props); // set bits only
            }
        }

        x.Tree.End();
        Handle(ref c, x, "Characteristic Value Handle", "att.valuehandle", false, out _);
        c.ReadUuid(uuidSize, "Characteristic UUID", "att.uuid", out _);
    }

    private static void HandleList(ref Cursor c, Ctx x, StringBuilder summary)
    {
        var count = 0;
        while (c.Remaining >= 2)
        {
            Handle(ref c, x, "Handle", "att.handle", count == 0, out _);
            count++;
        }

        summary.Append($" {count} handle(s)");
        if (c.Remaining > 0)
        {
            x.Tree.Malformed("odd number of bytes in the handle list", c.RestRange);
            c.Skip(c.Remaining);
        }
    }

    // Length-prefixed values of Read Multiple Variable Response and (with handles) Multiple Handle Value Notification.
    private static void VariableValues(ref Cursor c, FieldTreeBuilder tree, StringBuilder summary, bool withHandle)
    {
        var count = 0;
        while (c.Remaining >= (withHandle ? 4 : 2))
        {
            var start = c.Position;
            tree.Begin("Item", "att.multi", default, null, c.RangeAt(start, c.Remaining));
            if (withHandle)
            {
                c.U16("Handle", "att.handle", out _);
            }

            c.U16("Length", "att.length", out var length, null, Fmt.Dec);
            var take = Math.Min((int)length, c.Remaining);
            c.Bytes(take, "Value", "att.value", out _);
            if (length > take)
            {
                tree.Truncated($"value of {length} bytes announced, {take} present");
            }

            tree.End();
            count++;
        }

        summary.Append($" {count} item(s)");
    }

    // The value part of a read response, write or notification: hex, a decoded form for known UUIDs and the next layer.
    private static NextLayer? Value(ref Cursor c, Ctx x, StringBuilder summary)
    {
        var attr = x.Info?.Attribute;
        var count = c.Remaining;
        var at = c.Position;
        if (count == 0)
        {
            return null;
        }

        var span = c.Rest[..count].ToArray();
        var decoded = Decode(attr, span);
        c.Bytes(count, "Value", "att.value", out _);
        if (decoded is not null)
        {
            x.Tree.Add("Decoded", "att.value.decoded", FieldValue.OfText(decoded), decoded, null, 0, NodeFlags.Generated);
        }

        var shown = Convert.ToHexString(span.AsSpan(0, Math.Min(span.Length, 16))) + (span.Length > 16 ? "..." : "");
        summary.Append(decoded is null ? $" {shown}" : $" {shown} ({decoded})");
        if (attr?.Uuid is null)
        {
            x.Tree.Note("the characteristic of this handle is not known (no discovery was captured): no device protocol is applied", NodeFlags.Info);
        }

        var abs = x.Input.Offset + at;
        return attr?.Uuid is { } uuid ? new NextLayer("att.value", uuid.ToString(), x.Input.Buffer, abs, count) : null;
    }

    // Decoded form of a value for a few well known UUIDs.
    private static string? Decode(AttributeRef? attr, ReadOnlySpan<byte> value)
    {
        if (attr?.Uuid?.Short16 is not { } uuid)
        {
            return null;
        }

        return uuid switch
        {
            0x2A00 or 0x2A24 or 0x2A25 or 0x2A26 or 0x2A27 or 0x2A28 or 0x2A29 => $"\"{Encoding.UTF8.GetString(value).Replace('\0', ' ')}\"",
            0x2A19 when value.Length == 1 => $"{value[0]} %",
            0x2902 when value.Length == 2 => (value[0] & 3) switch
            {
                0 => "notifications and indications disabled", 1 => "notifications enabled", 2 => "indications enabled", _ => "notifications and indications enabled",
            },
            _ => null,
        };
    }

    private static NextLayer? SignedWrite(ref Cursor c, Ctx x, StringBuilder summary)
    {
        Handle(ref c, x, "Handle", "att.handle", true, out var target);
        summary.Append($" {target}");
        var valueLength = Math.Max(0, c.Remaining - 12);
        if (valueLength > 0)
        {
            c.Bytes(valueLength, "Value", "att.value", out _);
        }

        if (c.Remaining < 12)
        {
            c.Short("authentication signature", 12);
        }
        else
        {
            c.Bytes(12, "Authentication Signature", "att.signature", out _);
        }

        return null;
    }
}
