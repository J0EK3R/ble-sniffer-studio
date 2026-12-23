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
