// Bounded scan of the frame buffer with a display filter: used by the MCP tools and the export.

using System.Text.Json.Nodes;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Model;
using BleSnifferStudio.Storage;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// What a scan looked at.
/// </summary>
/// <param name="Scanned">Frames examined.</param>
/// <param name="Matched">Frames passed to the callback.</param>
/// <param name="NextSeq">Sequence number of the last frame examined (continue with this as <c>since</c>).</param>
/// <param name="LastSeq">Newest sequence number in the buffer when the scan started.</param>
/// <param name="Truncated">True when the scan stopped before the end of the buffer (limit or scan bound reached).</param>
public sealed record ScanResult(int Scanned, int Matched, long NextSeq, long LastSeq, bool Truncated);

/// <summary>
/// Scans frames in small windows so the capture engine lock is only held for a bounded copy.
/// </summary>
public static class DecodedQuery
{
    /// <summary>
    /// Frames copied from the engine per lock acquisition.
    /// </summary>
    public const int PageSize = 1000;

    /// <summary>
    /// Highest accepted scan bound.
    /// </summary>
    public const int MaxScan = 200_000;

    /// <summary>
    /// Examines up to <paramref name="maxScan"/> frames after <paramref name="since"/> (oldest first) and calls
    /// <paramref name="onMatch"/> for those that pass both filters; the callback returns false to stop.
    /// </summary>
    /// <param name="engine">The capture engine.</param>
    /// <param name="source">The dissection.</param>
    /// <param name="display">Display filter, or null.</param>
    /// <param name="filter">Existing JSON filter object, or null.</param>
    /// <param name="since">Only frames with a higher sequence number.</param>
    /// <param name="maxScan">Upper bound of examined frames (cost bound).</param>
    /// <param name="onMatch">Receives the frame and its tree.</param>
    /// <param name="ct">Cancellation.</param>
    public static ScanResult Scan(ISnifferEngine engine, IDissectionSource source, DisplayFilter? display, JsonNode? filter, long since, int maxScan,
        Func<Frame, DissectedFrame, bool> onMatch, CancellationToken ct = default)
    {
        var legacy = FrameFilter.Compile(filter);
        int scanned = 0, matched = 0;
        var next = since;
        long last;
        while (true)
        {
            var page = engine.GetFrameWindow(next, Math.Min(PageSize, maxScan - scanned), out last);
            if (page.Count == 0)
            {
                return new ScanResult(scanned, matched, next, last, false);
            }

            foreach (var frame in page)
            {
                ct.ThrowIfCancellationRequested();
                scanned++;
                next = frame.Seq;
                if (!legacy.Match(frame))
                {
                    continue;
                }

                var tree = source.Dissect(frame);
                if (display is not null && !display.Match(tree))
                {
                    continue;
                }

                matched++;
                if (!onMatch(frame, tree))
                {
                    return new ScanResult(scanned, matched, next, last, next < last);
                }
            }

            if (scanned >= maxScan)
            {
                return new ScanResult(scanned, matched, next, last, next < last);
            }
        }
    }
}
