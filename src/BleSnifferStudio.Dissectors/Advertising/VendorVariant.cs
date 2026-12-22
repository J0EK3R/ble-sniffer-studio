// Frame shapes of the supported advertising protocols and the matcher that finds the one a packet has.
//
// A controller hides its payload in the advertising data of a normal advertising packet. Which AD structure carries
// the payload depends on how the sending device can build advertising data, so every protocol has one or two "frame
// shapes". A shape is recognised by the exact length of the advertising data plus a few fixed bytes, among them the
// first bytes of the obfuscated payload (they are constant because they hold the obfuscated header and seed).
// The match is then confirmed by decoding: the seed bytes and the CRC16 only fit when shape, whitening values and
// payload really belong together.

using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;


/// <summary>
/// Fixed bytes that must appear at an offset of the advertising data.
/// </summary>
/// <param name="Offset">Offset inside the advertising data.</param>
/// <param name="Bytes">Expected values.</param>
public sealed record Segment(int Offset, byte[] Bytes);

/// <summary>
/// One recognisable frame shape of a protocol.
/// </summary>
/// <param name="Shape">Neutral name of the AD structure that carries the payload.</param>
/// <param name="AdLength">Exact length of the advertising data.</param>
/// <param name="Segments">Fixed bytes of the shape.</param>
/// <param name="PayloadOffset">Offset of the payload inside the advertising data.</param>
/// <param name="HeaderOffset">Position of the payload header in the whitening sequence of the second pass.</param>
/// <param name="Ctx2">Whitening value of the second pass.</param>
/// <param name="Slot">Number (1..3) of the device slot the identifier belongs to, or 0 when the shape has none.</param>
/// <param name="FillOffset">Offset of the two filler bytes behind a short payload, or -1 when the datagram length is fixed.</param>
/// <param name="Fill">Values of the filler bytes.</param>
/// <param name="DatagramLengths">Datagram lengths this shape can carry (the short one first).</param>
public sealed record VendorVariant(string Shape, int AdLength, Segment[] Segments, int PayloadOffset, int HeaderOffset, byte Ctx2, int Slot,
    int FillOffset, byte[] Fill, int[] DatagramLengths)
{
    /// <summary>
    /// True when the fixed bytes of the shape are present in <paramref name="ad"/>.
    /// </summary>
    public bool Matches(ReadOnlySpan<byte> ad)
    {
        if (ad.Length != AdLength)
        {
            return false;
        }

        foreach (var segment in Segments)
        {
            if (!ad.Slice(segment.Offset, segment.Bytes.Length).SequenceEqual(segment.Bytes))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// A shape that matched and what decoding its payload gave.
/// </summary>
/// <param name="Variant">The matching shape.</param>
/// <param name="Decoded">The decoded payload.</param>
public sealed record VendorMatch(VendorVariant Variant, DecodedPayload Decoded)
{
    /// <summary>
    /// Strong when seed and CRC16 confirm the match, otherwise weak (right shape, but the content does not check out).
    /// </summary>
    public Confidence Confidence => Decoded.SeedOk && Decoded.CrcOk ? Confidence.Strong : Confidence.Weak;
}

/// <summary>
/// Finds the frame shape of advertising data and decodes its payload.
/// </summary>
public static class VendorMatcher
{
    /// <summary>
    /// Matches <paramref name="ad"/> against <paramref name="variants"/>; null when no shape fits.
    /// </summary>
    public static VendorMatch? Find(ReadOnlySpan<byte> ad, IReadOnlyList<VendorVariant> variants)
    {
        foreach (var variant in variants)
        {
            if (variant.Matches(ad))
            {
                return Decode(ad, variant);
            }
        }

        return null;
    }

    // Decodes with every datagram length the shape allows. The length announced by the filler bytes is tried first;
    // a length whose seed and CRC16 are right wins, otherwise the announced one is reported (with its failures).
    private static VendorMatch Decode(ReadOnlySpan<byte> ad, VendorVariant variant)
    {
        var lengths = variant.DatagramLengths;
        var announced = lengths[0];
        if (variant.FillOffset >= 0 && !ad.Slice(variant.FillOffset, variant.Fill.Length).SequenceEqual(variant.Fill))
        {
            announced = lengths[^1]; // the filler bytes were overwritten: the long payload
        }

        DecodedPayload? fallback = null;
        foreach (var length in lengths.OrderBy(l => l == announced ? 0 : 1))
        {
            var decoded = AdvPayloadCodec.Decode(ad[variant.PayloadOffset..], variant.HeaderOffset, length, variant.Ctx2);
            if (decoded is null)
            {
                continue; // the payload does not fit into the advertising data
            }

            if (decoded.SeedOk && decoded.CrcOk)
            {
                return new VendorMatch(variant, decoded);
            }

            fallback ??= decoded;
        }

        // every shape leaves room for its shortest datagram, so one decode always succeeded
        return new VendorMatch(variant, fallback!);
    }
}
