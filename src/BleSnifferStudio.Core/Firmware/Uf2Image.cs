// A UF2 firmware image, parsed and checked block by block before anything is written to a dongle.
//
// The UF2 format (public specification): a file of 512 byte blocks. Each block starts with three magic words, carries up to
// 476 payload bytes for one target address and ends with a magic word. Parse enforces everything that does not need a manifest
// (structure, the family id of this dongle, the address window the studio may write); Verify compares the image with the
// numbers of the release manifest as well.

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace BleSnifferStudio.Firmware;

/// <summary>
/// A structurally valid UF2 image for this dongle.
/// </summary>
public sealed class Uf2Image
{
    /// <summary>Size of one UF2 block.</summary>
    public const int BlockSize = 512;

    /// <summary>First magic word of a block.</summary>
    public const uint Magic0 = 0x0A324655;

    /// <summary>Second magic word of a block.</summary>
    public const uint Magic1 = 0x9E5D5157;

    /// <summary>Last word of a block.</summary>
    public const uint MagicEnd = 0x0AB16F30;

    /// <summary>Flag: the block carries a family id.</summary>
    public const uint FlagFamilyId = 0x2000;

    private Uf2Image(byte[] bytes, uint start, uint end, int blocks, string sha256)
    {
        Bytes = bytes;
        FlashStart = start;
        FlashEnd = end;
        Blocks = blocks;
        Sha256 = sha256;
    }

    /// <summary>The whole file.</summary>
    public byte[] Bytes { get; }

    /// <summary>Lowest target address of all blocks.</summary>
    public uint FlashStart { get; }

    /// <summary>Highest block address plus its payload size (exclusive).</summary>
    public uint FlashEnd { get; }

    /// <summary>Number of blocks.</summary>
    public int Blocks { get; }

    /// <summary>SHA-256 of the file, lower case hex.</summary>
    public string Sha256 { get; }

    /// <summary>
    /// The payload of block 0 (the start of the image).
    /// </summary>
    public ReadOnlySpan<byte> FirstPayload => Bytes.AsSpan(32, (int)BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(16)));

    /// <summary>
    /// Parses and checks the structure; throws <see cref="FirmwareException"/> (<see cref="FirmwareError.ImageInvalid"/>).
    /// </summary>
    /// <param name="bytes">The file content.</param>
    public static Uf2Image Parse(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length % BlockSize != 0)
        {
            throw Bad("the file size is not a multiple of 512");
        }

        if (bytes.Length > FirmwareLimits.MaxImageBytes)
        {
            throw Bad("the file is larger than 1 MiB");
        }

        var count = bytes.Length / BlockSize;
        uint start = uint.MaxValue, end = 0;
        for (var i = 0; i < count; i++)
        {
            var (address, size) = CheckBlock(bytes.AsSpan(i * BlockSize, BlockSize), i, count);
            start = Math.Min(start, address);
            end = Math.Max(end, address + size);
        }

        return new Uf2Image(bytes, start, end, count, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    /// <summary>
    /// Compares the image with the manifest: size, SHA-256, block count and address range (the hash first, so a damaged
    /// download is reported as such).
    /// </summary>
    /// <param name="manifest">The release manifest.</param>
    public void Verify(ReleaseManifest manifest)
    {
        if (Bytes.Length != manifest.Uf2Size || Sha256 != manifest.Sha256)
        {
            throw new FirmwareException(FirmwareError.HashMismatch, "The downloaded file does not match the release (size or SHA-256 differs).");
        }

        if (Blocks != manifest.Blocks || FlashStart != manifest.FlashStart || FlashEnd != manifest.FlashEnd)
        {
            throw Bad("block count or address range differ from the manifest");
        }
    }

    // Checks one block; returns its target address and payload size.
    private static uint Word(ReadOnlySpan<byte> block, int n) => BinaryPrimitives.ReadUInt32LittleEndian(block[(n * 4)..]);

    private static (uint Address, uint Size) CheckBlock(ReadOnlySpan<byte> block, int index, int count)
    {
        if (Word(block, 0) != Magic0 || Word(block, 1) != Magic1 || Word(block, 127) != MagicEnd)
        {
            throw Bad($"block {index} has no UF2 magic numbers");
        }

        if (Word(block, 2) != FlagFamilyId)
        {
            throw Bad($"block {index} has flags 0x{Word(block, 2):X} instead of the family id flag 0x2000");
        }

        if (Word(block, 7) != FirmwareLimits.FamilyId)
        {
            throw Bad($"block {index} has family id 0x{Word(block, 7):X8}, not the nRF52840 family 0x{FirmwareLimits.FamilyId:X8}");
        }

        var address = Word(block, 3);
        var size = Word(block, 4);
        if (size is 0 or > FirmwareLimits.MaxBlockPayload)
        {
            throw Bad($"block {index} has an impossible payload size {size}");
        }

        if (address % FirmwareLimits.BlockAlignment != 0)
        {
            throw Bad($"block {index} is at 0x{address:X}, not aligned to {FirmwareLimits.BlockAlignment} bytes");
        }

        if (Word(block, 5) != index || Word(block, 6) != count)
        {
            throw Bad($"block {index} is numbered {Word(block, 5)} of {Word(block, 6)}");
        }

        // 64 bit sum: an address near 4 GiB must not wrap around into the allowed window
        if (address < FirmwareLimits.AppStart || (ulong)address + size > FirmwareLimits.AppEnd)
        {
            throw Bad($"block {index} writes 0x{address:X}+{size}, outside 0x{FirmwareLimits.AppStart:X}..0x{FirmwareLimits.AppEnd:X}");
        }

        return (address, size);
    }

    private static FirmwareException Bad(string detail) => new(FirmwareError.ImageInvalid, $"The firmware file is not valid ({detail}).");
}
