// Types shared by the engine, the MCP tools, MQTT and the UI.

using System.Text.Json.Nodes;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Engine;

/// <summary>
/// A consumer of the frame stream. <see cref="Offer"/> is called from the capture thread and must never block.
/// </summary>
public interface IFrameSubscriber
{
    /// <summary>
    /// Receives one frame (non-blocking; drop it if the consumer is too slow).
    /// </summary>
    void Offer(Frame frame);
}

/// <summary>
/// Answer of a frame query: the frames and the cursor information for paging.
/// </summary>
/// <param name="Frames">Chosen frames (oldest first, or newest first for descending order).</param>
/// <param name="NextSeq">The <c>since</c> value for the next call.</param>
/// <param name="LastSeq">Newest sequence number in the buffer.</param>
/// <param name="OldestSeq">Oldest sequence number in the buffer.</param>
/// <param name="Gap">True if frames after <c>since</c> were overwritten before they could be read.</param>
/// <param name="TotalMatches">Matching frames after <c>since</c> (before the limit).</param>
public sealed record FramesResult(IReadOnlyList<Frame> Frames, long NextSeq, long LastSeq, long OldestSeq, bool Gap, int TotalMatches);

/// <summary>
/// Answer of <see cref="ISnifferEngine.GetNewestFrames"/>: a bounded view for live displays.
/// </summary>
/// <param name="Frames">Matching frames, newest first.</param>
/// <param name="LastSeq">Newest sequence number in the buffer.</param>
/// <param name="Scanned">How many of the newest buffer frames were examined (never more than the scan window).</param>
public sealed record NewestFrames(IReadOnlyList<Frame> Frames, long LastSeq, int Scanned);

/// <summary>
/// Answer of <c>wait_for</c>.
/// </summary>
/// <param name="Matched">True if enough matching frames arrived.</param>
/// <param name="TimedOut">True if the wait ended because the time was up.</param>
/// <param name="WaitedMs">Time waited.</param>
/// <param name="Frames">Matching frames.</param>
/// <param name="NextSeq">The <c>since</c> value for the next call.</param>
/// <param name="LastSeq">Newest sequence number in the buffer.</param>
/// <param name="Link">Link state when the wait ended early because the dongle went away (otherwise null).</param>
public sealed record WaitResult(bool Matched, bool TimedOut, long WaitedMs, IReadOnlyList<Frame> Frames, long NextSeq, long LastSeq, string? Link);

/// <summary>
/// Options of the engine.
/// </summary>
public sealed class EngineOptions
{
    /// <summary>
    /// Ring buffer capacity in frames.
    /// </summary>
    public int BufferFrames { get; init; } = 20000;

    /// <summary>
    /// Directory for recordings and exports.
    /// </summary>
    public string RecordDir { get; init; } = "recordings";

    /// <summary>
    /// First reconnect delay.
    /// </summary>
    public TimeSpan RetryInitial { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Maximum reconnect delay.
    /// </summary>
    public TimeSpan RetryMax { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Application name written into capture files.
    /// </summary>
    public string Application { get; init; } = StudioInfo.Name;

    /// <summary>
    /// Turns the dissection layer on (connection tracking, field trees, GATT map). Off restores the plain decoder behaviour.
    /// </summary>
    public bool Dissect { get; init; } = true;

    /// <summary>
    /// Extra dissector modules (for example the vendor protocols of the Dissectors project); ignored when <see cref="Dissect"/> is off.
    /// </summary>
    public IReadOnlyList<Dissection.IDissectorModule> DissectorModules { get; init; } = [];

    /// <summary>
    /// Window in ms in which the same frame heard by two different dongles counts once (multi dongle mode; 0 = off).
    /// </summary>
    public int DedupeWindowMs { get; init; } = 5;

    /// <summary>
    /// Lists the serial ports (for the dongle candidates of <c>list_dongles</c>); null = no candidates are reported.
    /// </summary>
    public Link.IPortEnumerator? Ports { get; init; }

    /// <summary>
    /// VID:PID list that makes a port a dongle candidate.
    /// </summary>
    public IReadOnlyList<string> UsbIds { get; init; } = Link.PortSelection.DefaultUsbIds;

    /// <summary>
    /// Port ownership shared with the port selectors (for the <c>claimed_by</c> of the candidates).
    /// </summary>
    public Link.PortClaims? Claims { get; init; }
}

/// <summary>
/// The operations of the capture engine; MCP tools, MQTT and the UI use only this contract.
/// </summary>
public interface ISnifferEngine
{
    /// <summary>
    /// Read access to dissected frames and connections; null when dissection is switched off.
    /// </summary>
    IDissectionSource? Dissection => null;

    /// <summary>
    /// Link state ("connected", "disconnected", "released").
    /// </summary>
    string LinkState { get; }

    /// <summary>
    /// Sequence number of the newest frame.
    /// </summary>
    long LastSeq { get; }

    /// <summary>
    /// Directory of the recordings.
    /// </summary>
    string RecordDir { get; }

    /// <summary>
    /// Snapshot of the engine for the <c>status</c> tool and the MQTT status topic.
    /// </summary>
    JsonObject Status();

    /// <summary>
    /// Merges <paramref name="updates"/> into the configuration and applies it (<paramref name="start"/> overrides running).
    /// </summary>
    Task<JsonObject> ConfigureAsync(JsonObject updates, bool? start, CancellationToken ct = default);

    /// <summary>
    /// Starts capturing.
    /// </summary>
    Task<JsonObject> StartAsync(CancellationToken ct = default);

    /// <summary>
    /// Stops capturing (the buffer stays).
    /// </summary>
    Task<JsonObject> StopAsync(CancellationToken ct = default);

    /// <summary>
    /// Follows one BLE device (<paramref name="address"/> may be "off").
    /// </summary>
    Task<JsonObject> FollowDeviceAsync(string address, int? addrType, CancellationToken ct = default);

    /// <summary>
    /// Releases the serial port (no automatic reconnect).
    /// </summary>
    Task DisconnectAsync();

    /// <summary>
    /// Takes the serial port again.
    /// </summary>
    void Connect();

    /// <summary>
    /// Inserts a marker frame into the stream.
    /// </summary>
    Frame Mark(string label);

    // ---- multi dongle additions (default implementations keep the single dongle fakes compiling) ----

    /// <summary>
    /// True when two or more dongles are configured: answers then carry the id of the dongle they belong to.
    /// </summary>
    bool IsMulti => false;

    /// <summary>
    /// Ids of all configured dongles (enabled or not), in configuration order.
    /// </summary>
    IReadOnlyList<string> DongleIds => [];

    /// <summary>
    /// The <c>list_dongles</c> answer: every configured dongle with its state, plus the serial ports that look like a dongle.
    /// </summary>
    JsonObject ListDongles() => new() { ["dongles"] = new JsonArray(), ["candidates"] = new JsonArray() };

    /// <summary>
    /// <see cref="Status()"/> of one dongle (the classic status shape with that dongle's own state and counters).
    /// </summary>
    JsonObject Status(string? dongle) => dongle is null ? Status() : throw new Config.ConfigException("this engine has no dongle selection");

    /// <summary>
    /// <see cref="ConfigureAsync(JsonObject, bool?, CancellationToken)"/> for one dongle (null = all enabled dongles).
    /// </summary>
    Task<JsonObject> ConfigureAsync(JsonObject updates, bool? start, string? dongle, CancellationToken ct = default) =>
        dongle is null ? ConfigureAsync(updates, start, ct) : throw new Config.ConfigException("this engine has no dongle selection");

    /// <summary>
    /// <see cref="StartAsync(CancellationToken)"/> for one dongle (null = all enabled dongles).
    /// </summary>
    Task<JsonObject> StartAsync(string? dongle, CancellationToken ct = default) =>
        dongle is null ? StartAsync(ct) : throw new Config.ConfigException("this engine has no dongle selection");

    /// <summary>
    /// <see cref="StopAsync(CancellationToken)"/> for one dongle (null = all enabled dongles).
    /// </summary>
    Task<JsonObject> StopAsync(string? dongle, CancellationToken ct = default) =>
        dongle is null ? StopAsync(ct) : throw new Config.ConfigException("this engine has no dongle selection");

    /// <summary>
    /// <see cref="FollowDeviceAsync(string, int?, CancellationToken)"/> on a named dongle; without one an idle BLE dongle is chosen.
    /// </summary>
    Task<JsonObject> FollowDeviceAsync(string address, int? addrType, string? dongle, CancellationToken ct = default) =>
        dongle is null ? FollowDeviceAsync(address, addrType, ct) : throw new Config.ConfigException("this engine has no dongle selection");

    /// <summary>
    /// Releases the port of one dongle (null = all).
    /// </summary>
    Task DisconnectAsync(string? dongle) =>
        dongle is null ? DisconnectAsync() : throw new Config.ConfigException("this engine has no dongle selection");

    /// <summary>
    /// Takes the port of one dongle again (null = all).
    /// </summary>
    void Connect(string? dongle)
    {
        if (dongle is not null)
        {
            throw new Config.ConfigException("this engine has no dongle selection");
        }

        Connect();
    }

    /// <summary>
    /// <see cref="RecordStart(string, string)"/> for the frames of one dongle (null = all dongles).
    /// </summary>
    JsonObject RecordStart(string name, string format, string? dongle) =>
        dongle is null ? RecordStart(name, format) : throw new Config.ConfigException("this engine has no dongle selection");

    /// <summary>
    /// Frames after <paramref name="since"/> that match the filter.
    /// </summary>
    FramesResult GetFrames(long since, int limit, JsonNode? filter, string order);

    /// <summary>
    /// The newest <paramref name="limit"/> frames that match the filter, looking only at the newest
    /// <see cref="SnifferEngine.NewestScanWindow"/> frames: the work does not grow with the buffer size (live displays).
    /// </summary>
    NewestFrames GetNewestFrames(int limit, JsonNode? filter);

    /// <summary>
    /// At most <paramref name="max"/> frames after <paramref name="since"/>, oldest first (a bounded copy under the lock,
    /// for scans that must not hold the reader up). <paramref name="lastSeq"/> is the newest sequence number.
    /// </summary>
    IReadOnlyList<Frame> GetFrameWindow(long since, int max, out long lastSeq);

    /// <summary>
    /// Waits until <paramref name="count"/> matching frames exist after <paramref name="since"/> (default: now).
    /// </summary>
    Task<WaitResult> WaitForAsync(JsonNode? filter, long? since, double timeoutS, int count, CancellationToken ct = default);

    /// <summary>
    /// Starts a live recording of the current mode's packets.
    /// </summary>
    JsonObject RecordStart(string name, string format);

    /// <summary>
    /// Finishes the live recording.
    /// </summary>
    JsonObject RecordStop();

    /// <summary>
    /// Exports frames still in the ring buffer (retroactive recording).
    /// </summary>
    JsonObject SavePcap(string name, long since, long? until, JsonNode? filter, int limit, string format);

    /// <summary>
    /// Newest recordings in the record directory.
    /// </summary>
    JsonArray ListRecordings(int limit);

    /// <summary>
    /// Empties the ring buffer (and optionally the device table); sequence numbers continue.
    /// </summary>
    JsonObject ClearBuffer(bool devices);

    /// <summary>
    /// Devices seen so far.
    /// </summary>
    JsonObject ListDevices(string kind, int? minRssi, double? seenWithinS, string sort, int limit);

    /// <summary>
    /// Registers a consumer of the frame stream.
    /// </summary>
    void Subscribe(IFrameSubscriber subscriber);

    /// <summary>
    /// Removes a subscriber (no frame is offered to it afterwards, a call in flight may still finish).
    /// </summary>
    void Unsubscribe(IFrameSubscriber subscriber);
}
