// Tests of the firmware models: the release manifest (contract C1), UF2 parsing and verification, version ordering.
// No I/O and no network: the contract fixture is a copy of the example of the firmware release contract.

using System.Buffers.Binary;
using System.Text.Json.Nodes;
using BleSnifferStudio.Firmware;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class FirmwareModelTests
{
    private static string FixtureText => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", "firmware", "manifest-2.2.0.json"));

    // The image the fixture manifest describes.
    private static byte[] FixtureImage => Uf2Builder.Contiguous("SIMFW 2.2.0\n", 188);

    // The fixture with one value replaced (path "uf2.size" or "version").
    private static string Mutated(string path, JsonNode? value)
    {
        var root = JsonNode.Parse(FixtureText)!.AsObject();
        var parts = path.Split('.');
        var target = root;
        foreach (var part in parts[..^1])
        {
            target = target[part]!.AsObject();
        }

        if (value is null)
        {
            target.Remove(parts[^1]);
        }
        else
        {
            target[parts[^1]] = value;
        }

        return root.ToJsonString();
    }

    private static FirmwareError CodeOf(Action action) => Assert.Throws<FirmwareException>(action).Code;

    [Fact]
    public void TheContractFixtureParses()
    {
        var m = ReleaseManifest.Parse(FixtureText);
        Assert.Equal("2.2.0", m.Version);
        Assert.Equal("v2.2.0", m.Tag);
        Assert.Equal("nRF52840 MDK USB Dongle", m.BootloaderModel);
        Assert.Equal("nRF52840-Dongle-v1", m.BootloaderBoardId);
        Assert.True(m.HasCommand);
        Assert.Equal(188, m.Blocks);
        Assert.Equal(0x1000u, m.FlashStart);
        Assert.Equal(0xCC00u, m.FlashEnd);
        Assert.Equal(0xADA52840u, m.FamilyId);
    }

    [Fact]
    public void AManifestWithoutAcceptedListHasOnlyThePrimaryIdentity()
    {
        var m = ReleaseManifest.Parse(FixtureText);
        Assert.Equal([new BootloaderIdentity("nRF52840 MDK USB Dongle", "nRF52840-Dongle-v1")], m.AcceptedBootloaders);
    }

    // The fixture with a bootloader.accepted list.
    private static string WithAccepted(JsonNode accepted) => Mutated("bootloader.accepted", accepted);

    [Fact]
    public void TheAcceptedListFollowsThePrimaryAndDuplicatesAreIgnored()
    {
        var accepted = new JsonArray(
            new JsonObject { ["model"] = "Makerdiary nRF52840 MDK USB Dongle", ["board_id"] = "nRF52840-MDK-USB-DONGLE" },
            new JsonObject { ["model"] = "nRF52840 MDK USB Dongle", ["board_id"] = "nRF52840-Dongle-v1", ["extra"] = 1 }, // the primary again, unknown key
            new JsonObject { ["model"] = "Makerdiary nRF52840 MDK USB Dongle", ["board_id"] = "nRF52840-MDK-USB-DONGLE" });

        var m = ReleaseManifest.Parse(WithAccepted(accepted));

        Assert.Equal([new BootloaderIdentity("nRF52840 MDK USB Dongle", "nRF52840-Dongle-v1"),
            new BootloaderIdentity("Makerdiary nRF52840 MDK USB Dongle", "nRF52840-MDK-USB-DONGLE")], m.AcceptedBootloaders);
        Assert.Equal("nRF52840 MDK USB Dongle", m.BootloaderModel); // the primary stays what old studios read
    }

    [Fact]
    public void MalformedAcceptedEntriesRejectTheManifest()
    {
        var nine = new JsonArray(Enumerable.Range(0, 9).Select(i => (JsonNode)new JsonObject { ["model"] = "m" + i, ["board_id"] = "b" + i }).ToArray());
        JsonNode[] bad =
        [
            new JsonArray(new JsonObject { ["model"] = "", ["board_id"] = "b" }),
            new JsonArray(new JsonObject { ["model"] = "m" }),
            new JsonArray("not an object"),
            JsonValue.Create("not a list")!,
            nine,
        ];
        foreach (var node in bad)
        {
            Assert.Equal(FirmwareError.ManifestInvalid, CodeOf(() => ReleaseManifest.Parse(WithAccepted(node))));
        }
    }

    [Theory]
    [InlineData("schema", 2)]
    [InlineData("schema", 0)]
    [InlineData("version", "2.2")]
    [InlineData("tag", "v2.2.1")]
    [InlineData("board", "other_board")]
    [InlineData("name", "something-else")]
    [InlineData("min_studio", "latest")]
    [InlineData("commit", "abc")]
    [InlineData("uf2.file", "../evil.uf2")]
    [InlineData("uf2.file", "sub/x.uf2")]
    [InlineData("uf2.file", "C:x.uf2")]
    [InlineData("uf2.file", "firmware.bin")]
    [InlineData("uf2.sha256", "ABC")]
    [InlineData("uf2.size", 1000)]
    [InlineData("uf2.blocks", 187)]
    [InlineData("uf2.family_id", "0x12345678")]
    [InlineData("uf2.flash_start", "0x0")]
    [InlineData("uf2.flash_start", "0xFFF")]
    [InlineData("uf2.flash_end", "0xAD100")]
    [InlineData("uf2.flash_end", "0x1000")]
    [InlineData("uf2.flash_start", "1000")]
    [InlineData("caps", "ble")]
    public void EveryRuleRejectsItsViolation(string path, object value)
    {
        var node = JsonValue.Create(value);
        Assert.Equal(FirmwareError.ManifestInvalid, CodeOf(() => ReleaseManifest.Parse(Mutated(path, node))));
    }

    [Theory]
    [InlineData("schema")]
    [InlineData("bootloader")]
    [InlineData("bootloader.model")]
    [InlineData("uf2")]
    [InlineData("uf2.sha256")]
    [InlineData("caps")]
    [InlineData("min_studio")]
    public void AMissingFieldIsRejected(string path) =>
        Assert.Equal(FirmwareError.ManifestInvalid, CodeOf(() => ReleaseManifest.Parse(Mutated(path, null))));

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{not json")]
    public void NonJsonIsRejected(string text) => Assert.Equal(FirmwareError.ManifestInvalid, CodeOf(() => ReleaseManifest.Parse(text)));

    [Fact]
    public void MinStudioDecidesWhoMayFlash()
    {
        var m = ReleaseManifest.Parse(FixtureText);
        Assert.True(m.IsUsableBy("0.5.2"));
        Assert.True(m.IsUsableBy("0.6.0"));
        Assert.False(m.IsUsableBy("0.5.1"));
        Assert.False(m.IsUsableBy("garbage"));
    }

    [Fact]
    public void TheMatchingImageVerifies()
    {
        var image = Uf2Image.Parse(FixtureImage);
        image.Verify(ReleaseManifest.Parse(FixtureText));
        Assert.Equal(188, image.Blocks);
        Assert.StartsWith("SIMFW 2.2.0", System.Text.Encoding.ASCII.GetString(image.FirstPayload));
    }

    [Fact]
    public void AChangedByteIsAHashMismatch()
    {
        var bytes = FixtureImage;
        bytes[100] ^= 1;
        var image = Uf2Image.Parse(bytes); // still structurally fine
        Assert.Equal(FirmwareError.HashMismatch, CodeOf(() => image.Verify(ReleaseManifest.Parse(FixtureText))));
    }

    [Fact]
    public void ADifferentRangeWithTheSameHashIsRejected()
    {
        // a manifest that lies about the range but names the right hash
        var lying = Mutated("uf2.flash_end", "0xCB00");
        var image = Uf2Image.Parse(FixtureImage);
        Assert.Equal(FirmwareError.ImageInvalid, CodeOf(() => image.Verify(ReleaseManifest.Parse(lying))));
    }

    // Replaces one 32 bit word of one block.
    private static byte[] WithWord(int block, int word, uint value)
    {
        var bytes = FixtureImage;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(block * 512 + word * 4), value);
        return bytes;
    }

    public static TheoryData<string, byte[]> BrokenImages => new()
    {
        { "not a multiple of 512", new byte[1000] },
        { "empty", [] },
        { "first magic", WithWord(3, 0, 0) },
        { "second magic", WithWord(3, 1, 0) },
        { "end magic", WithWord(3, 127, 0) },
        { "flags without family id", WithWord(3, 2, 0) },
        { "family id", WithWord(3, 7, 0xADA52841) },
        { "payload zero", WithWord(3, 4, 0) },
        { "payload too large", WithWord(3, 4, 257) },
        { "address not aligned", WithWord(3, 3, 0x1000 + 3 * 256 + 4) },
        { "block number", WithWord(3, 5, 4) },
        { "block count", WithWord(3, 6, 187) },
        { "address zero (MBR)", WithWord(0, 3, 0) },
        { "address below the application", WithWord(0, 3, 0xFFF) },
        { "address above the limit", WithWord(5, 3, 0xAD000) },
        { "address wraps around", WithWord(5, 3, 0xFFFFFF00) },
        { "bootloader region", WithWord(5, 3, 0xF4000) },
    };

    [Theory]
    [MemberData(nameof(BrokenImages))]
    public void BrokenImagesAreRefusedBeforeAnythingElse(string why, byte[] bytes)
    {
        Assert.True(why.Length > 0);
        Assert.Equal(FirmwareError.ImageInvalid, CodeOf(() => Uf2Image.Parse(bytes)));
    }

    [Fact]
    public void AnImageOverTheSizeCapIsRefused() =>
        Assert.Equal(FirmwareError.ImageInvalid, CodeOf(() => Uf2Image.Parse(new byte[FirmwareLimits.MaxImageBytes + 512])));

    [Fact]
    public void TheRealPrebuiltImageParsesWhenTheFirmwareRepositoryIsNextToUs()
    {
        // informational: whatever image the firmware repository holds today must pass the structural rules
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../ble-sniffer-firmware/firmware/prebuilt/xn297l_sniffer_nrf52840_mdk_usb_dongle.uf2"));
        if (!File.Exists(path))
        {
            return;
        }

        var image = Uf2Image.Parse(File.ReadAllBytes(path));
        Assert.Equal(FirmwareLimits.AppStart, image.FlashStart);
        Assert.InRange(image.FlashEnd, FirmwareLimits.AppStart + 1, FirmwareLimits.AppEnd);
    }

    [Theory]
    [InlineData("2.2.0", "2.1.0", 1)]
    [InlineData("2.1.0", "2.0.9", 1)]
    [InlineData("2.10.0", "2.9.0", 1)]
    [InlineData("2.1.0", "2.1.0", 0)]
    [InlineData("2.0.9", "2.2.0", -1)]
    public void VersionsCompareNumerically(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(FirmwareLimits.ParseVersion(a)!.CompareTo(FirmwareLimits.ParseVersion(b))));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2.1")]
    [InlineData("2.1.0.1")]
    [InlineData("2.1.x")]
    [InlineData("v2.1.0")]
    [InlineData("2..0")]
    [InlineData("-1.0.0")]
    [InlineData("2.1.0-rc1")]
    public void NonVersionsDoNotParse(string? text) => Assert.Null(FirmwareLimits.ParseVersion(text));

    [Fact]
    public void EveryErrorCodeHasAHint()
    {
        foreach (var code in Enum.GetValues<FirmwareError>())
        {
            Assert.NotEmpty(Hints.Of(code));
        }
    }
}
