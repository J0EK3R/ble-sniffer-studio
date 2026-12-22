// Names of Bluetooth protocol values used by the dissectors: GATT UUIDs, ATT opcodes and errors, SMP codes, link layer errors.
//
// The tables are curated and written for this project from the public Bluetooth assigned numbers; they are not a
// complete copy of any registry. Vendor UUIDs that appear in the team's captures are marked as such.

using BleSnifferStudio.Protocol;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Lookup of names for numbers and UUIDs.
/// </summary>
public static class BleNames
{
    private static readonly Dictionary<ushort, string> Uuid16 = new()
    {
        [0x1800] = "Generic Access", [0x1801] = "Generic Attribute", [0x1802] = "Immediate Alert", [0x1803] = "Link Loss",
        [0x1804] = "Tx Power", [0x1805] = "Current Time", [0x1809] = "Health Thermometer", [0x180A] = "Device Information",
        [0x180D] = "Heart Rate", [0x180F] = "Battery", [0x1810] = "Blood Pressure", [0x1812] = "Human Interface Device",
        [0x1816] = "Cycling Speed and Cadence", [0x1818] = "Cycling Power", [0x1819] = "Location and Navigation",
        [0x181A] = "Environmental Sensing", [0x181C] = "User Data",
        [0x2800] = "Primary Service", [0x2801] = "Secondary Service", [0x2802] = "Include", [0x2803] = "Characteristic",
        [0x2900] = "Characteristic Extended Properties", [0x2901] = "Characteristic User Description",
        [0x2902] = "Client Characteristic Configuration", [0x2903] = "Server Characteristic Configuration",
        [0x2904] = "Characteristic Presentation Format", [0x2905] = "Characteristic Aggregate Format", [0x2906] = "Valid Range",
        [0x2908] = "Report Reference",
        [0x2A00] = "Device Name", [0x2A01] = "Appearance", [0x2A02] = "Peripheral Privacy Flag", [0x2A03] = "Reconnection Address",
        [0x2A04] = "Peripheral Preferred Connection Parameters", [0x2A05] = "Service Changed", [0x2A19] = "Battery Level",
        [0x2A23] = "System ID", [0x2A24] = "Model Number String", [0x2A25] = "Serial Number String", [0x2A26] = "Firmware Revision String",
        [0x2A27] = "Hardware Revision String", [0x2A28] = "Software Revision String", [0x2A29] = "Manufacturer Name String",
        [0x2A37] = "Heart Rate Measurement", [0x2A38] = "Body Sensor Location", [0x2A39] = "Heart Rate Control Point",
        [0x2A4A] = "HID Information", [0x2A4B] = "Report Map", [0x2A4C] = "HID Control Point", [0x2A4D] = "Report",
        [0x2A4E] = "Protocol Mode", [0x2A50] = "PnP ID", [0x2AA6] = "Central Address Resolution",
        // seen in captures of third party hubs; the roles are what the captures show, not an official registration
        [0xAE3A] = "vendor service (observed)", [0xAE3B] = "vendor write characteristic (observed)",
        [0xAE3C] = "vendor notify characteristic (observed)",
    };

    private static readonly Dictionary<string, string> Uuid128 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["00001623-1212-EFDE-1623-785FEABCD123"] = "LEGO Wireless Protocol 3 hub service (observed)",
        ["00001624-1212-EFDE-1623-785FEABCD123"] = "LEGO Wireless Protocol 3 hub characteristic (observed)",
    };

    private static readonly Dictionary<int, string> Companies = new()
    {
        [0x0006] = "Microsoft", [0x004C] = "Apple, Inc.", [0x0059] = "Nordic Semiconductor ASA", [0x0075] = "Samsung Electronics Co. Ltd.",
        [0x00E0] = "Google", [0x0087] = "Garmin International, Inc.", [0x0157] = "Anhui Huami Information Technology Co., Ltd.",
    };

    private static readonly Dictionary<int, string> AttOps = new()
    {
        [0x01] = "Error Response", [0x02] = "Exchange MTU Request", [0x03] = "Exchange MTU Response", [0x04] = "Find Information Request",
        [0x05] = "Find Information Response", [0x06] = "Find By Type Value Request", [0x07] = "Find By Type Value Response",
        [0x08] = "Read By Type Request", [0x09] = "Read By Type Response", [0x0A] = "Read Request", [0x0B] = "Read Response",
        [0x0C] = "Read Blob Request", [0x0D] = "Read Blob Response", [0x0E] = "Read Multiple Request", [0x0F] = "Read Multiple Response",
        [0x10] = "Read By Group Type Request", [0x11] = "Read By Group Type Response", [0x12] = "Write Request", [0x13] = "Write Response",
        [0x16] = "Prepare Write Request", [0x17] = "Prepare Write Response", [0x18] = "Execute Write Request",
        [0x19] = "Execute Write Response", [0x1B] = "Handle Value Notification", [0x1D] = "Handle Value Indication",
        [0x1E] = "Handle Value Confirmation", [0x20] = "Read Multiple Variable Request", [0x21] = "Read Multiple Variable Response",
        [0x23] = "Multiple Handle Value Notification", [0x52] = "Write Command", [0xD2] = "Signed Write Command",
    };

    private static readonly Dictionary<int, string> AttErrors = new()
    {
        [0x01] = "Invalid Handle", [0x02] = "Read Not Permitted", [0x03] = "Write Not Permitted", [0x04] = "Invalid PDU",
        [0x05] = "Insufficient Authentication", [0x06] = "Request Not Supported", [0x07] = "Invalid Offset",
        [0x08] = "Insufficient Authorization", [0x09] = "Prepare Queue Full", [0x0A] = "Attribute Not Found",
        [0x0B] = "Attribute Not Long", [0x0C] = "Insufficient Encryption Key Size", [0x0D] = "Invalid Attribute Value Length",
        [0x0E] = "Unlikely Error", [0x0F] = "Insufficient Encryption", [0x10] = "Unsupported Group Type",
        [0x11] = "Insufficient Resources", [0x12] = "Database Out Of Sync", [0x13] = "Value Not Allowed",
        [0xFC] = "Write Request Rejected", [0xFD] = "Client Characteristic Configuration Descriptor Improperly Configured",
        [0xFE] = "Procedure Already in Progress", [0xFF] = "Out of Range",
    };

    private static readonly Dictionary<int, string> SmpCodes = new()
    {
        [0x01] = "Pairing Request", [0x02] = "Pairing Response", [0x03] = "Pairing Confirm", [0x04] = "Pairing Random",
        [0x05] = "Pairing Failed", [0x06] = "Encryption Information", [0x07] = "Central Identification", [0x08] = "Identity Information",
        [0x09] = "Identity Address Information", [0x0A] = "Signing Information", [0x0B] = "Security Request", [0x0C] = "Pairing Public Key",
        [0x0D] = "Pairing DHKey Check", [0x0E] = "Pairing Keypress Notification",
    };

    private static readonly Dictionary<int, string> SmpErrors = new()
    {
        [0x01] = "Passkey Entry Failed", [0x02] = "OOB Not Available", [0x03] = "Authentication Requirements", [0x04] = "Confirm Value Failed",
        [0x05] = "Pairing Not Supported", [0x06] = "Encryption Key Size", [0x07] = "Command Not Supported", [0x08] = "Unspecified Reason",
        [0x09] = "Repeated Attempts", [0x0A] = "Invalid Parameters", [0x0B] = "DHKey Check Failed", [0x0C] = "Numeric Comparison Failed",
        [0x0D] = "BR/EDR Pairing in Progress", [0x0E] = "Cross-transport Key Derivation Not Allowed", [0x0F] = "Key Rejected",
    };

    private static readonly Dictionary<int, string> LlErrors = new()
    {
        [0x05] = "Authentication Failure", [0x06] = "PIN or Key Missing", [0x08] = "Connection Timeout", [0x0C] = "Command Disallowed",
        [0x0D] = "Insufficient Resources", [0x0E] = "Insufficient Security", [0x12] = "Invalid Parameters",
        [0x13] = "Remote User Terminated Connection", [0x14] = "Remote Device Terminated Connection due to Low Resources",
        [0x15] = "Remote Device Terminated Connection due to Power Off", [0x16] = "Connection Terminated By Local Host",
        [0x1A] = "Unsupported Remote Feature", [0x1E] = "Invalid LL Parameters", [0x1F] = "Unspecified Error",
        [0x20] = "Unsupported LL Parameter Value", [0x22] = "LL Response Timeout", [0x23] = "LL Procedure Collision",
        [0x28] = "Instant Passed", [0x29] = "Pairing With Unit Key Not Supported", [0x2A] = "Different Transaction Collision",
        [0x3B] = "Unacceptable Connection Parameters", [0x3D] = "Connection Terminated due to MIC Failure",
        [0x3E] = "Connection Failed to be Established",
    };

    private static readonly string[] CoreVersions =
        ["1.0b", "1.1", "1.2", "2.0", "2.1", "3.0", "4.0", "4.1", "4.2", "5.0", "5.1", "5.2", "5.3", "5.4"];

    private static readonly string[] IoCapabilities = ["DisplayOnly", "DisplayYesNo", "KeyboardOnly", "NoInputNoOutput", "KeyboardDisplay"];

    /// <summary>
    /// Name of a UUID, or null if it has none in the curated tables.
    /// </summary>
    public static string? Uuid(Uuid uuid) => uuid.Short16 is { } s ? Uuid16.GetValueOrDefault(s) : Uuid128.GetValueOrDefault(uuid.ToString());

    /// <summary>
    /// Name of a company identifier, or null.
    /// </summary>
    public static string? Company(int id) => Companies.GetValueOrDefault(id);

    /// <summary>
    /// Name of an ATT opcode (the method with the command and signature bits), or null.
    /// </summary>
    public static string? AttOpcode(int opcode) => AttOps.GetValueOrDefault(opcode);

    /// <summary>
    /// Name of an ATT error code; 0x80-0x9F are application errors.
    /// </summary>
    public static string? AttError(int code) => AttErrors.GetValueOrDefault(code) ?? (code is >= 0x80 and <= 0x9F ? "Application Error" : null);

    /// <summary>
    /// Name of an SMP command code.
    /// </summary>
    public static string? SmpCode(int code) => SmpCodes.GetValueOrDefault(code);

    /// <summary>
    /// Name of an SMP pairing failure reason.
    /// </summary>
    public static string? SmpError(int code) => SmpErrors.GetValueOrDefault(code);

    /// <summary>
    /// Name of an SMP IO capability.
    /// </summary>
    public static string? IoCapability(int code) => code >= 0 && code < IoCapabilities.Length ? IoCapabilities[code] : null;

    /// <summary>
    /// Name of a link layer / HCI error code (disconnect reasons).
    /// </summary>
    public static string? LlError(int code) => LlErrors.GetValueOrDefault(code);

    /// <summary>
    /// Bluetooth Core specification version of an LL version number, or null.
    /// </summary>
    public static string? CoreVersion(int version) => version >= 0 && version < CoreVersions.Length ? "Core " + CoreVersions[version] : null;

    /// <summary>
    /// Name of an LL control opcode.
    /// </summary>
    public static string? LlOpcode(int opcode) => BleAdvParser.LlControlName(opcode);

    /// <summary>
    /// Names of the set bits of a GATT characteristic properties byte, e.g. <c>Read, Notify</c>.
    /// </summary>
    public static string CharacteristicProperties(int properties)
    {
        string[] names = ["Broadcast", "Read", "Write Without Response", "Write", "Notify", "Indicate", "Signed Write", "Extended Properties"];
        var set = names.Where((_, bit) => (properties & (1 << bit)) != 0).ToArray();
        return set.Length == 0 ? "none" : string.Join(", ", set);
    }

    /// <summary>
    /// Name of an AD structure type, or null.
    /// </summary>
    public static string? AdType(int type) => type switch
    {
        0x01 => "Flags", 0x02 => "Incomplete List of 16-bit Service UUIDs", 0x03 => "Complete List of 16-bit Service UUIDs",
        0x04 => "Incomplete List of 32-bit Service UUIDs", 0x05 => "Complete List of 32-bit Service UUIDs",
        0x06 => "Incomplete List of 128-bit Service UUIDs", 0x07 => "Complete List of 128-bit Service UUIDs",
        0x08 => "Shortened Local Name", 0x09 => "Complete Local Name", 0x0A => "Tx Power Level", 0x12 => "Peripheral Connection Interval Range",
        0x14 => "List of 16-bit Service Solicitation UUIDs", 0x15 => "List of 128-bit Service Solicitation UUIDs", 0x16 => "Service Data - 16-bit UUID",
        0x17 => "Public Target Address", 0x18 => "Random Target Address", 0x19 => "Appearance", 0x1A => "Advertising Interval",
        0x1B => "LE Bluetooth Device Address", 0x1C => "LE Role", 0x20 => "Service Data - 32-bit UUID", 0x21 => "Service Data - 128-bit UUID",
        0x24 => "URI", 0x3D => "3D Information Data", 0xFF => "Manufacturer Specific Data",
        _ => null,
    };
}
