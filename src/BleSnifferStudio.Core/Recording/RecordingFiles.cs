// File naming and creation for recordings and exports (port of the helpers in pcapwriter.py).

using System.Text.RegularExpressions;
using BleSnifferStudio.Model;
using BleSnifferStudio.Protocol;

namespace BleSnifferStudio.Recording;

/// <summary>
/// Invalid recording request (bad name, nothing to save, mixed kinds, ...); the message is shown verbatim.
/// </summary>
public sealed class RecordingException(string message) : Exception(message);

/// <summary>
/// Naming rules and the exclusive creation of capture files.
/// </summary>
public static partial class RecordingFiles
{
    /// <summary>
    /// pcapng format name.
    /// </summary>
    public const string FormatPcapng = "pcapng";

    /// <summary>
    /// Classic pcap format name.
    /// </summary>
    public const string FormatPcap = "pcap";

    /// <summary>
    /// Maximum number of markers returned in a result.
    /// </summary>
    public const int MarkListMax = 100;

    // No path separators, no leading dot.
    [GeneratedRegex(@"^[A-Za-z0-9_-][A-Za-z0-9._-]{0,63}\z")]
    private static partial Regex NamePattern();

    /// <summary>
    /// File extension for a format name.
    /// </summary>
    public static string Extension(string format) => format switch
    {
        FormatPcapng => ".pcapng",
        "jsonl" => ".jsonl",
        "text" => ".txt",
        "csv" => ".csv",
        _ => ".pcap",
    };

    /// <summary>
    /// pcap link type for a frame kind.
    /// </summary>
    public static int LinkType(string kind) => kind == FrameKinds.Ble ? BlePhdr.LinkType : Xn297l.LinkTypeUser0;

    /// <summary>
    /// Returns <paramref name="name"/> if it is a safe file name stem.
    /// </summary>
    public static string CheckName(string? name) =>
        name is not null && NamePattern().IsMatch(name)
            ? name
            : throw new RecordingException("name must be 1-64 characters of A-Z a-z 0-9 . _ - (no path, no leading dot)");

    /// <summary>
    /// Validates the format name.
    /// </summary>
    public static string CheckFormat(string format) =>
        format is FormatPcapng or FormatPcap ? format : throw new RecordingException("format must be 'pcapng' or 'pcap'");

    /// <summary>
    /// Creates the packet writer of a format on a stream.
    /// </summary>
    public static IPacketWriter CreateWriter(Stream stream, string format, int linkType, string application) =>
        format == FormatPcapng ? new PcapngWriter(stream, linkType, application) : new PcapWriter(stream, linkType);

    // "<name>-<UTC yyyymmddThhmmssmmm>[-<n>].<ext>"
    private static string FileName(string name, string format, DateTime utc, int suffix) =>
        $"{CheckName(name)}-{utc:yyyyMMdd'T'HHmmssfff}{(suffix > 0 ? "-" + suffix : "")}{Extension(format)}";

    /// <summary>
    /// Exclusively creates <c>&lt;directory&gt;/&lt;file name&gt;</c>; an existing file is never overwritten.
    /// A "-1", "-2", ... suffix is tried if two calls happen within the same millisecond.
    /// </summary>
    public static (string Path, FileStream Stream) Create(string directory, string name, string format, IClock clock)
    {
        Directory.CreateDirectory(directory);
        var utc = DateTime.UnixEpoch.AddTicks(clock.NowUs() * 10);
        for (var suffix = 0; suffix < 1000; suffix++)
        {
            var path = Path.Combine(directory, FileName(name, format, utc, suffix));
            try
            {
                return (path, new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            }
            catch (IOException) when (File.Exists(path))
            {
                // taken: try the next suffix
            }
        }

        throw new RecordingException("cannot find a free file name; try again");
    }
}
