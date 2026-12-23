// Writes UF2 files. The simulation uses it to make a stand-in firmware image and the tests use it to make valid and
// deliberately broken images; the real firmware images come from the release build, never from here.

using System.Buffers.Binary;

namespace BleSnifferStudio.Firmware;

/// <summary>
/// Builds UF2 images from address / payload pairs.
/// </summary>
public static class Uf2Builder
{
    /// <summary>
    /// A contiguous image of <paramref name="blocks"/> blocks of 256 payload bytes starting at <paramref name="start"/>. The
    /// payload begins with <paramref name="banner"/> (text), the rest is a fixed pattern, so equal arguments give equal files.
    /// </summary>
    /// <param name="banner">Text at the very start of the image.</param>
    /// <param name="blocks">Number of blocks.</param>
    /// <param name="start">Target address of block 0.</param>
    /// <param name="family">Family id written into every block.</param>
    public static byte[] Contiguous(string banner, int blocks, uint start = FirmwareLimits.AppStart, uint family = FirmwareLimits.FamilyId)
    {
        var payload = new byte[blocks * 256];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i * 31 + 7);
        }

        System.Text.Encoding.ASCII.GetBytes(banner).CopyTo(payload, 0);
        return Build(Enumerable.Range(0, blocks).Select(i => (start + (uint)(i * 256), (ReadOnlyMemory<byte>)payload.AsMemory(i * 256, 256))).ToList(), family);
    }

    private static void Put(Span<byte> block, int word, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(block[(word * 4)..], value);

    /// <summary>
    /// Writes one block per entry; block numbers and the block count are filled in.
    /// </summary>
    /// <param name="parts">Target address and payload of each block (at most 476 bytes).</param>
    /// <param name="family">Family id written into every block.</param>
    public static byte[] Build(IReadOnlyList<(uint Address, ReadOnlyMemory<byte> Payload)> parts, uint family = FirmwareLimits.FamilyId)
    {
        var file = new byte[parts.Count * Uf2Image.BlockSize];
        for (var i = 0; i < parts.Count; i++)
        {
            var block = file.AsSpan(i * Uf2Image.BlockSize, Uf2Image.BlockSize);
            Put(block, 0, Uf2Image.Magic0);
            Put(block, 1, Uf2Image.Magic1);
            Put(block, 2, Uf2Image.FlagFamilyId);
            Put(block, 3, parts[i].Address);
            Put(block, 4, (uint)parts[i].Payload.Length);
            Put(block, 5, (uint)i);
            Put(block, 6, (uint)parts.Count);
            Put(block, 7, family);
            parts[i].Payload.Span.CopyTo(block[32..]);
            Put(block, 127, Uf2Image.MagicEnd);
        }

        return file;
    }
}
