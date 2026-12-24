// The release manifest (contract C1, schema 1) that every firmware release carries as manifest.json.
//
// Parse reads and validates it completely: a manifest that breaks one rule is rejected as a whole, so the rest of the update
// code can trust the numbers in it. The text of the contract lives in the firmware repository; the rules enforced here are
// listed in docs/firmware-update.md.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BleSnifferStudio.Firmware;

/// <summary>
/// The validated content of a release manifest.
/// </summary>
public sealed class ReleaseManifest
{
    /// <summary>
    /// The newest schema this studio understands.
    /// </summary>
    public const int SupportedSchema = 1;

    /// <summary>
    /// Most entries <c>bootloader.accepted</c> may have.
    /// </summary>
    public const int MaxAccepted = 8;

    private ReleaseManifest()
    {
    }

    /// <summary>The text the manifest was parsed from (kept so a download can be stored unchanged).</summary>
    public string Json { get; private init; } = "";

    /// <summary>Firmware version, <c>X.Y.Z</c>.</summary>
    public string Version { get; private init; } = "";

    /// <summary>Release tag, <c>vX.Y.Z</c>.</summary>
    public string Tag { get; private init; } = "";

    /// <summary>Model line the drive's <c>INFO_UF2.TXT</c> must show.</summary>
    public string BootloaderModel { get; private init; } = "";

    /// <summary>Board id the drive's <c>INFO_UF2.TXT</c> must show.</summary>
    public string BootloaderBoardId { get; private init; } = "";

    /// <summary>
    /// Every bootloader identity this release accepts: the primary pair first, then the <c>bootloader.accepted</c> entries
    /// (duplicates removed).
    /// </summary>
    public IReadOnlyList<BootloaderIdentity> AcceptedBootloaders { get; private init; } = [];

    /// <summary>Capability tokens of the firmware (<c>ble</c>, <c>uf2boot</c>).</summary>
    public IReadOnlyList<string> Caps { get; private init; } = [];

    /// <summary>File name of the UF2 asset (a plain name).</summary>
    public string Uf2File { get; private init; } = "";

    /// <summary>Byte size of the UF2 file.</summary>
    public int Uf2Size { get; private init; }

    /// <summary>SHA-256 of the UF2 file, 64 lower case hex digits.</summary>
    public string Sha256 { get; private init; } = "";

    /// <summary>UF2 family id.</summary>
    public uint FamilyId { get; private init; }

    /// <summary>Lowest target address of the image.</summary>
    public uint FlashStart { get; private init; }

    /// <summary>End (exclusive) of the highest block.</summary>
    public uint FlashEnd { get; private init; }

    /// <summary>Number of 512 byte blocks of the file.</summary>
    public int Blocks { get; private init; }

    /// <summary>Lowest studio version that may flash this image.</summary>
    public string MinStudio { get; private init; } = "";

    /// <summary>Commit the release was built from.</summary>
    public string Commit { get; private init; } = "";

    /// <summary>
    /// Parses and validates a manifest; throws <see cref="FirmwareException"/> (<see cref="FirmwareError.ManifestInvalid"/>).
    /// </summary>
    /// <param name="json">The text of manifest.json.</param>
    public static ReleaseManifest Parse(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject ?? throw Bad("the manifest is not a JSON object");
        }
        catch (JsonException ex)
        {
            throw Bad("the manifest is not valid JSON: " + ex.Message);
        }

        var schema = Int(root, "schema");
        if (schema is < 1 or > SupportedSchema)
        {
            throw Bad($"schema {schema} is not supported (this studio reads schema {SupportedSchema})");
        }

        if (Text(root, "name") != FirmwareLimits.ProjectName)
        {
            throw Bad("name is not " + FirmwareLimits.ProjectName);
        }

        var version = Text(root, "version");
        if (FirmwareLimits.ParseVersion(version) is null)
        {
            throw Bad("version is not X.Y.Z");
        }

        var tag = Text(root, "tag");
        if (tag != "v" + version)
        {
            throw Bad("tag does not match version");
        }

        if (Text(root, "board") != FirmwareLimits.Board)
        {
            throw Bad("board is not " + FirmwareLimits.Board);
        }

        var boot = Obj(root, "bootloader");
        var uf2 = Obj(root, "uf2");
        var manifest = new ReleaseManifest
        {
            Json = json,
            Version = version,
            Tag = tag,
            BootloaderModel = NonEmpty(boot, "model"),
            BootloaderBoardId = NonEmpty(boot, "board_id"),
            AcceptedBootloaders = ReadAccepted(boot),
            Caps = ReadCaps(root),
            Uf2File = Text(uf2, "file"),
            Uf2Size = Int(uf2, "size"),
            Sha256 = Text(uf2, "sha256"),
            FamilyId = Hex(uf2, "family_id"),
            FlashStart = Hex(uf2, "flash_start"),
            FlashEnd = Hex(uf2, "flash_end"),
            Blocks = Int(uf2, "blocks"),
            MinStudio = Text(root, "min_studio"),
            Commit = Text(root, "commit"),
        };
        manifest.Validate();
        return manifest;
    }

    /// <summary>
    /// True when this studio version may flash the image (<c>min_studio</c>).
    /// </summary>
    /// <param name="studioVersion">Version of the running studio, <c>X.Y.Z</c>.</param>
    public bool IsUsableBy(string studioVersion) =>
        FirmwareLimits.ParseVersion(studioVersion) is { } studio && studio >= FirmwareLimits.ParseVersion(MinStudio)!;

    /// <summary>
    /// True when the firmware understands <c>bootloader uf2</c>.
    /// </summary>
    public bool HasCommand => Caps.Contains(FirmwareLimits.CommandCapability);

    // The cross-field rules (a field that parsed may still be nonsense).
    private void Validate()
    {
        if (FirmwareLimits.ParseVersion(MinStudio) is null)
        {
            throw Bad("min_studio is not X.Y.Z");
        }

        if (Commit.Length != 40 || !Commit.All(c => char.IsAsciiHexDigitLower(c)))
        {
            throw Bad("commit is not 40 lower case hex digits");
        }

        if (Sha256.Length != 64 || !Sha256.All(c => char.IsAsciiHexDigitLower(c)))
        {
            throw Bad("sha256 is not 64 lower case hex digits");
        }

        // a plain file name: no directory part, no parent reference, a .uf2 file
        if (Uf2File.Length == 0 || Uf2File.Contains('/') || Uf2File.Contains('\\') || Uf2File.Contains("..", StringComparison.Ordinal)
            || Uf2File.Contains(':') || !Uf2File.EndsWith(".uf2", StringComparison.Ordinal))
        {
            throw Bad("uf2.file is not a plain .uf2 file name");
        }

        if (FamilyId != FirmwareLimits.FamilyId)
        {
            throw Bad("uf2.family_id is not the nRF52840 family id");
        }

        if (Blocks < 1 || Uf2Size != 512 * Blocks || Uf2Size > FirmwareLimits.MaxImageBytes)
        {
            throw Bad("uf2.size is not 512 times uf2.blocks (or too large)");
        }

        if (FlashStart < FirmwareLimits.AppStart || FlashStart >= FlashEnd || FlashEnd > FirmwareLimits.AppEnd)
        {
            throw Bad($"the flash range 0x{FlashStart:X}..0x{FlashEnd:X} is outside 0x{FirmwareLimits.AppStart:X}..0x{FirmwareLimits.AppEnd:X}");
        }
    }

    private static FirmwareException Bad(string detail) => new(FirmwareError.ManifestInvalid, $"The release manifest is not usable ({detail}).");

    private static JsonObject Obj(JsonObject parent, string key) => parent[key] as JsonObject ?? throw Bad($"{key} is missing");

    private static string Text(JsonObject parent, string key) =>
        parent[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw Bad($"{key} is missing or not text");

    private static string NonEmpty(JsonObject parent, string key) => Text(parent, key) is { Length: > 0 } s ? s : throw Bad($"{key} is empty");

    private static int Int(JsonObject parent, string key) =>
        parent[key] is JsonValue v && v.TryGetValue<int>(out var n) ? n : throw Bad($"{key} is missing or not an integer");

    // "0x1000" style number.
    private static uint Hex(JsonObject parent, string key)
    {
        var text = Text(parent, key);
        return text.StartsWith("0x", StringComparison.Ordinal) && uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var n)
            ? n
            : throw Bad($"{key} is not a 0x hex number");
    }

    // The primary pair followed by the optional "accepted" list; a malformed entry rejects the whole manifest.
    private static List<BootloaderIdentity> ReadAccepted(JsonObject boot)
    {
        var all = new List<BootloaderIdentity> { new(NonEmpty(boot, "model"), NonEmpty(boot, "board_id")) };
        if (boot["accepted"] is null)
        {
            return all;
        }

        if (boot["accepted"] is not JsonArray list || list.Count > MaxAccepted)
        {
            throw Bad($"bootloader.accepted is not a list of at most {MaxAccepted} entries");
        }

        foreach (var node in list)
        {
            var entry = node as JsonObject ?? throw Bad("a bootloader.accepted entry is not an object");
            var identity = new BootloaderIdentity(NonEmpty(entry, "model"), NonEmpty(entry, "board_id"));
            if (!all.Contains(identity))
            {
                all.Add(identity); // a repeated pair is ignored
            }
        }

        return all;
    }

    private static List<string> ReadCaps(JsonObject root) =>
        root["caps"] is JsonArray array && array.All(n => n is JsonValue v && v.TryGetValue<string>(out _))
            ? [.. array.Select(n => n!.GetValue<string>())]
            : throw Bad("caps is missing or not a list of text");
}
