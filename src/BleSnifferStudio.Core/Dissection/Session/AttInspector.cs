// Ingest-time reading of ATT PDUs: request / response matching and GATT discovery learning.
//
// Only the facts the analyzer needs are parsed here (which handle, which type, what a discovery response teaches).
// The field tree for display is built by AttDissector from the same bytes; the two never share state.

using BleSnifferStudio.Model;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Stateless ATT parsing helpers for the analyzer.
/// </summary>
internal static class AttInspector
{
    // ATT opcodes (Core Spec Vol 3 Part F 3.4; numbers checked against an independent host stack, see docs/ble-stack.md)
    public const byte ErrorRsp = 0x01, MtuReq = 0x02, FindInfoReq = 0x04, FindInfoRsp = 0x05, FindTypeReq = 0x06, FindTypeRsp = 0x07,
        ReadTypeReq = 0x08, ReadTypeRsp = 0x09, ReadReq = 0x0A, ReadRsp = 0x0B, ReadBlobReq = 0x0C, ReadBlobRsp = 0x0D,
        ReadMultiReq = 0x0E, ReadGroupReq = 0x10, ReadGroupRsp = 0x11, WriteReq = 0x12, PrepareWriteReq = 0x16, ExecWriteReq = 0x18,
        Notify = 0x1B, Indicate = 0x1D, Confirm = 0x1E, ReadMultiVarReq = 0x20, NotifyMulti = 0x23, WriteCmd = 0x52, SignedWriteCmd = 0xD2;

    private static readonly ushort[] CccdValues = [0x0001, 0x0002, 0x0003];

    /// <summary>
    /// True for opcodes that start a request/response pair.
    /// </summary>
    public static bool IsRequest(byte op) => op is MtuReq or FindInfoReq or FindTypeReq or ReadTypeReq or ReadReq or ReadBlobReq
        or ReadMultiReq or ReadGroupReq or WriteReq or PrepareWriteReq or ExecWriteReq or ReadMultiVarReq;

    /// <summary>
    /// True for opcodes that answer a request (the error response is handled separately).
    /// </summary>
    public static bool IsResponse(byte op) => op is 0x03 or FindInfoRsp or FindTypeRsp or ReadTypeRsp or ReadRsp or ReadBlobRsp or 0x0F
        or ReadGroupRsp or 0x13 or 0x17 or 0x19 or 0x21;

    /// <summary>
    /// The response opcode that answers <paramref name="request"/>.
    /// </summary>
    public static byte ResponseOf(byte request) => request == ReadMultiVarReq ? (byte)0x21 : (byte)(request + 1);

    /// <summary>
    /// Reads the parts of a request that its response needs.
    /// </summary>
    public static AttRequest ParseRequest(byte op, ReadOnlySpan<byte> pdu, Frame frame)
    {
        ushort first = pdu.Length >= 3 ? U16(pdu, 1) : (ushort)0;
        ushort second = pdu.Length >= 5 ? U16(pdu, 3) : (ushort)0;
        Uuid? type = null, valueUuid = null;
        if (op is ReadTypeReq or ReadGroupReq && pdu.Length >= 5 && Uuid.TryRead(pdu[5..], out var t))
        {
            type = t;
        }
        else if (op == FindTypeReq && pdu.Length >= 7)
        {
            type = Uuid.FromShort(U16(pdu, 5));
            valueUuid = Uuid.TryRead(pdu[7..], out var v) ? v : null;
        }

        return new AttRequest(op, first, second, type, valueUuid, frame);
    }

    /// <summary>
    /// The handle of an attribute operation (reads, writes, notifications, errors), or null for other PDUs.
    /// </summary>
    public static ushort? PrimaryHandle(ReadOnlySpan<byte> pdu) => pdu[0] switch
    {
        ReadReq or ReadBlobReq or WriteReq or PrepareWriteReq or Notify or Indicate or WriteCmd or SignedWriteCmd or ReadMultiReq
            or ReadMultiVarReq or NotifyMulti => pdu.Length >= 3 ? U16(pdu, 1) : null,
        ErrorRsp => pdu.Length >= 5 ? U16(pdu, 2) : null,
        _ => null,
    };

    /// <summary>
    /// Updates the GATT cache from a response to a discovery request.
    /// </summary>
    public static void Learn(GattCache cache, int connectionId, AttRequest request, ReadOnlySpan<byte> response)
    {
        switch (request.Opcode)
        {
            case ReadGroupReq when response[0] == ReadGroupRsp && request.Type is { } group && group.Short16 is 0x2800 or 0x2801:
                LearnServices(cache, connectionId, response);
                break;
            case ReadTypeReq when response[0] == ReadTypeRsp && request.Type?.Short16 == 0x2803:
                LearnCharacteristics(cache, connectionId, response);
                break;
            case FindInfoReq when response[0] == FindInfoRsp:
                LearnInformation(cache, connectionId, response);
                break;
            case FindTypeReq when response[0] == FindTypeRsp && request.Type?.Short16 is 0x2800 && request.ValueUuid is { } service:
                for (var i = 1; i + 4 <= response.Length; i += 4)
                {
                    cache.Put(new AttributeRef(U16(response, i), AttrKind.Service, service, 0, U16(response, i + 2), null, AttrQuality.Discovered), connectionId);
                }

                break;
            case ReadReq when response[0] == ReadRsp:
                // The device name is only taken from a plain Read (offset 0) of a handle that this connection's discovery
                // identified as Device Name: not from a Read Blob (a later part of the value) and not from a handle that
                // is only remembered from an earlier connection (the table may have changed since).
                if (cache.Resolve(request.Handle, connectionId) is { Uuid: { } u, Quality: AttrQuality.Discovered } && u.Short16 == 0x2A00)
                {
                    cache.DeviceName = System.Text.Encoding.UTF8.GetString(response[1..]).Replace('\0', ' ');
                }

                break;
        }
    }

    /// <summary>
    /// Guesses a Client Characteristic Configuration write to an unknown handle (value 0100 / 0200 / 0300).
    /// </summary>
    public static void InferCccd(GattCache cache, int connectionId, ReadOnlySpan<byte> pdu)
    {
        if (pdu.Length != 5 || !CccdValues.Contains(U16(pdu, 3)) || PrimaryHandle(pdu) is not { } handle || handle < 2
            || cache.Resolve(handle, connectionId) is not null)
        {
            return;
        }

        cache.PutIfAbsent(new AttributeRef(handle, AttrKind.Descriptor, Uuid.FromShort(0x2902), 0, handle, null, AttrQuality.Inferred), connectionId);
        var value = (ushort)(handle - 1); // the descriptor follows its characteristic value
        var props = (byte)(U16(pdu, 3) == 2 ? 0x20 : 0x10);
        cache.PutIfAbsent(new AttributeRef(value, AttrKind.CharacteristicValue, null, props, value, null, AttrQuality.Inferred), connectionId);
    }

    // Read By Group Type response: [length] then (handle, end handle, UUID) entries.
    private static void LearnServices(GattCache cache, int connectionId, ReadOnlySpan<byte> rsp)
    {
        if (rsp.Length < 2 || rsp[1] is not (6 or 20))
        {
            return;
        }

        int len = rsp[1];
        for (var i = 2; i + len <= rsp.Length; i += len)
        {
            if (Uuid.TryRead(rsp.Slice(i + 4, len - 4), out var uuid))
            {
                cache.Put(new AttributeRef(U16(rsp, i), AttrKind.Service, uuid, 0, U16(rsp, i + 2), null, AttrQuality.Discovered), connectionId);
            }
        }
    }

    // Read By Type response for characteristic declarations: (handle, properties, value handle, UUID) entries.
    private static void LearnCharacteristics(GattCache cache, int connectionId, ReadOnlySpan<byte> rsp)
    {
        if (rsp.Length < 2 || rsp[1] is not (7 or 21))
        {
            return;
        }

        int len = rsp[1];
        for (var i = 2; i + len <= rsp.Length; i += len)
        {
            if (!Uuid.TryRead(rsp.Slice(i + 5, len - 5), out var uuid))
            {
                continue;
            }

            var declaration = U16(rsp, i);
            var properties = rsp[i + 2];
            var valueHandle = U16(rsp, i + 3);
            cache.Put(new AttributeRef(declaration, AttrKind.CharacteristicDeclaration, uuid, properties, declaration, null, AttrQuality.Discovered), connectionId);
            cache.Put(new AttributeRef(valueHandle, AttrKind.CharacteristicValue, uuid, properties, valueHandle, null, AttrQuality.Discovered), connectionId);
        }
    }

    // Find Information response: format 1 = 16 bit UUIDs, 2 = 128 bit UUIDs; (handle, UUID) pairs.
    private static void LearnInformation(GattCache cache, int connectionId, ReadOnlySpan<byte> rsp)
    {
        if (rsp.Length < 2 || rsp[1] is not (1 or 2))
        {
            return;
        }

        var uuidLen = rsp[1] == 1 ? 2 : 16;
        for (var i = 2; i + 2 + uuidLen <= rsp.Length; i += 2 + uuidLen)
        {
            if (!Uuid.TryRead(rsp.Slice(i + 2, uuidLen), out var type))
            {
                continue;
            }

            var handle = U16(rsp, i);
            var (kind, uuid) = type.Short16 switch
            {
                0x2800 or 0x2801 => (AttrKind.Service, (Uuid?)null),
                0x2802 => (AttrKind.Other, null),
                0x2803 => (AttrKind.CharacteristicDeclaration, null),
                >= 0x2900 and <= 0x29FF => (AttrKind.Descriptor, type),
                _ => (AttrKind.CharacteristicValue, type),
            };
            cache.PutIfAbsent(new AttributeRef(handle, kind, uuid, 0, handle, null, AttrQuality.Discovered), connectionId);
        }
    }

    /// <summary>
    /// Little endian 16 bit value at <paramref name="offset"/>.
    /// </summary>
    public static ushort U16(ReadOnlySpan<byte> data, int offset) => (ushort)(data[offset] | (data[offset + 1] << 8));
}
