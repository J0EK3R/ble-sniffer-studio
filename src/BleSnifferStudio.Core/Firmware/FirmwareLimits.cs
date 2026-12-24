// The fixed numbers of the dongle's flash layout and of the release contract. One place, so the verification code and the
// tests agree and nobody has to guess what a constant means.

using System.Globalization;

namespace BleSnifferStudio.Firmware;

/// <summary>
/// Flash layout and identity of the supported dongle (nRF52840 MDK USB Dongle).
/// </summary>
public static class FirmwareLimits
{
    /// <summary>
    /// Lowest address the studio ever writes. Below it lives the Nordic MBR; the application starts after it.
    /// </summary>
    public const uint AppStart = 0x1000;

    /// <summary>
    /// First address the studio never writes (exclusive upper bound). The bootloader of the dongle only accepts application
    /// blocks below it (confirmed in its source); an image must end at or below it.
    /// </summary>
    public const uint AppEnd = 0xAD000;

    /// <summary>
    /// UF2 family id of the nRF52840 application images of this dongle.
    /// </summary>
    public const uint FamilyId = 0xADA52840;

    /// <summary>
    /// The Zephyr board name of the only supported board.
    /// </summary>
    public const string Board = "nrf52840_mdk_usb_dongle";

    /// <summary>
    /// The <c>Model:</c> line of the primary bootloader identity (UF2 bootloader 0.2.13).
    /// </summary>
    public const string BootloaderModel = "nRF52840 MDK USB Dongle";

    /// <summary>
    /// The <c>Board-ID:</c> line of the primary bootloader identity (UF2 bootloader 0.2.13).
    /// </summary>
    public const string BootloaderBoardId = "nRF52840-Dongle-v1";

    /// <summary>
    /// The <c>Model:</c> line of the second bootloader identity (UF2 bootloader 0.7.1).
    /// </summary>
    public const string BootloaderModel071 = "Makerdiary nRF52840 MDK USB Dongle";

    /// <summary>
    /// The <c>Board-ID:</c> line of the second bootloader identity (UF2 bootloader 0.7.1).
    /// </summary>
    public const string BootloaderBoardId071 = "nRF52840-MDK-USB-DONGLE";

    /// <summary>
    /// The bootloader identities this studio always accepts (also for a local file, which has no manifest); a manifest may add more.
    /// </summary>
    public static IReadOnlyList<BootloaderIdentity> KnownBootloaders { get; } =
    [
        new(BootloaderModel, BootloaderBoardId),
        new(BootloaderModel071, BootloaderBoardId071),
    ];

    /// <summary>
    /// Repository the releases come from.
    /// </summary>
    public const string Repository = "J0EK3R/ble-sniffer-firmware";

    /// <summary>
    /// Name of the project in the manifest.
    /// </summary>
    public const string ProjectName = "ble-sniffer-firmware";

    /// <summary>
    /// Largest payload of one block the bootloader accepts.
    /// </summary>
    public const int MaxBlockPayload = 256;

    /// <summary>
    /// Alignment of every block address the bootloader accepts.
    /// </summary>
    public const uint BlockAlignment = 256;

    /// <summary>
    /// Largest manifest the studio reads (bytes).
    /// </summary>
    public const int MaxManifestBytes = 64 * 1024;

    /// <summary>
    /// Largest UF2 file the studio reads or accepts (bytes).
    /// </summary>
    public const int MaxImageBytes = 1024 * 1024;

    /// <summary>
    /// First firmware version that understands <c>bootloader uf2</c> (the capability token is what counts, see
    /// <c>DongleLink.SupportsBootloaderCommand</c>).
    /// </summary>
    public const string CommandCapability = "uf2boot";

    /// <summary>
    /// Parses a version <c>X.Y.Z</c> (three numeric parts, nothing else); null when it is anything else.
    /// </summary>
    public static Version? ParseVersion(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var parts = text.Split('.');
        if (parts.Length != 3 || parts.Any(p => p.Length == 0 || p.Length > 5 || !p.All(char.IsAsciiDigit)))
        {
            return null;
        }

        return new Version(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture),
            int.Parse(parts[2], CultureInfo.InvariantCulture));
    }
}
