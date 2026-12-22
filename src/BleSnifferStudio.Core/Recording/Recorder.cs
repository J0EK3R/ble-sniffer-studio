// Live recording sink and ring-buffer export (port of Recorder and export_frames of pcapwriter.py).

using System.Text.Json.Nodes;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Recording;

/// <summary>
/// Live recording sink: the engine calls <see cref="Write"/> for every frame while a recording is active.
/// </summary>
public sealed class Recorder(string directory, IClock? clock = null, string application = StudioInfo.Name)
{
    /// <summary>
    /// Maximum idle time of buffered data before it is flushed to disk on the next write.
    /// </summary>
    public const double FlushIntervalS = 0.5;

    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly object _lock = new();
    private Active? _active;
    private string? _failure; // guarded by _lock

    // State of the running recording.
    private sealed class Active
    {
        public required Stream File { get; init; }
        public required IPacketWriter Writer { get; init; }
        public required string Path { get; init; }
        public required string Kind { get; init; }
        public required long StartedUs { get; init; }
        public long FlushedUs { get; set; }
        public int Frames { get; set; }
        public List<(long T, string Label)> Marks { get; } = [];
        public string? Comment { get; set; }
    }

    /// <summary>
    /// Directory the files are written to.
    /// </summary>
    public string Directory { get; } = directory;

    /// <summary>
    /// Creates the packet writer of a new recording (replaceable in tests to simulate a failing disk).
    /// </summary>
    internal Func<Stream, string, int, string, IPacketWriter> WriterFactory { get; set; } = RecordingFiles.CreateWriter;

    /// <summary>
    /// Wraps the file stream of a new recording (replaceable in tests to simulate a disk that fails when closing).
    /// </summary>
    internal Func<FileStream, Stream> StreamWrapper { get; set; } = file => file;

    /// <summary>
    /// Why the last recording was ended by an error (null if it was not); cleared when a recording starts.
    /// </summary>
    public string? Failure
    {
        get { lock (_lock) { return _failure; } }
        private set { lock (_lock) { _failure = value; } }
    }

    /// <summary>
    /// True while a recording is running.
    /// </summary>
    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _active is not null;
            }
        }
    }

    // Several markers before one packet share its comment.
    internal static string JoinComment(string? pending, string label) => pending is null ? label : pending + " | " + label;

    /// <summary>
    /// Starts recording frames of <paramref name="kind"/> ("ble" or "xn"); one recording at a time.
    /// </summary>
    public JsonObject Start(string name, string kind, string format = RecordingFiles.FormatPcapng)
    {
        RecordingFiles.CheckFormat(format);
        lock (_lock)
        {
            if (_active is not null)
            {
                throw new RecordingException($"already recording to {Path.GetFileName(_active.Path)}; stop it first");
            }

            var (path, file) = RecordingFiles.Create(Directory, name, format, _clock);
            var stream = StreamWrapper(file);
            var writer = WriterFactory(stream, format, RecordingFiles.LinkType(kind), application);
            Failure = null; // a new recording starts without the error of the previous one
            var now = _clock.NowUs();
            _active = new Active { File = stream, Writer = writer, Path = path, Kind = kind, StartedUs = now, FlushedUs = now };
            return new JsonObject { ["recording"] = true, ["file"] = Path.GetFileName(path), ["path"] = Path.GetFullPath(path) };
        }
    }

    /// <summary>
    /// Feeds one frame (called under the engine lock from the reader thread).
    /// </summary>
    public void Write(Frame frame)
    {
        lock (_lock)
        {
            if (_active is not { } a)
            {
                return;
            }

            if (frame.Kind == FrameKinds.Mark)
            {
                a.Marks.Add((frame.TMs, frame.Label ?? ""));
                a.Comment = JoinComment(a.Comment, frame.Label ?? "");
                return;
            }

            if (frame.Kind != a.Kind)
            {
                return;
            }

            a.Writer.WritePacket(frame.TsUs, FramePackets.Payload(frame)!, a.Comment);
            a.Comment = null;
            a.Frames++;
            var now = _clock.NowUs();
            if (now - a.FlushedUs > FlushIntervalS * 1_000_000)
            {
                a.File.Flush();
                a.FlushedUs = now;
            }
        }
    }

    /// <summary>
    /// Ends the running recording after an error (disk full, file removed, ...): closes the file as far as possible and
    /// remembers <paramref name="reason"/> in <see cref="Failure"/>. Capture itself is not affected.
    /// </summary>
    public void Abort(string reason)
    {
        lock (_lock)
        {
            if (_active is not { } a)
            {
                return;
            }

            _active = null;
            _failure = $"recording to {Path.GetFileName(a.Path)} stopped: {reason}";
            try
            {
                a.File.Dispose(); // may flush and fail again: the file is lost either way
            }
            catch (IOException)
            {
                // already reported through the failure text
            }
        }
    }

    /// <summary>
    /// Finishes the recording and returns its summary (error if none is active).
    /// </summary>
    public JsonObject Stop()
    {
        lock (_lock)
        {
            var a = _active ?? throw new RecordingException("no recording is active");
            _active = null;
            a.File.Dispose();
            return Result(a.Path, a.Frames, a.StartedUs, a.Marks, _clock);
        }
    }

    /// <summary>
    /// Summary of the running recording for <c>status</c> (null if idle).
    /// </summary>
    public JsonObject? Status()
    {
        lock (_lock)
        {
            return _active is not { } a
                ? null
                : new JsonObject
                {
                    ["active"] = true, ["name"] = Path.GetFileName(a.Path), ["frames"] = a.Frames, ["bytes"] = a.File.Position,
                };
        }
    }

    /// <summary>
    /// Newest recordings in the recording directory.
    /// </summary>
    public JsonArray List(int limit = 20)
    {
        var result = new JsonArray();
        if (!System.IO.Directory.Exists(Directory))
        {
            return result;
        }

        var files = new DirectoryInfo(Directory).EnumerateFiles()
            .Where(f => f.Name.EndsWith(".pcapng", StringComparison.Ordinal) || f.Name.EndsWith(".pcap", StringComparison.Ordinal))
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(limit);
        foreach (var f in files)
        {
            result.Add(new JsonObject
            {
                ["file"] = f.Name, ["bytes"] = f.Length, ["mtime_ms"] = new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
            });
        }

        return result;
    }

    // Common answer of record_stop and save_pcap.
    internal static JsonObject Result(string path, int frames, long startedUs, List<(long T, string Label)> marks, IClock clock) => new()
    {
        ["path"] = Path.GetFullPath(path),
        ["file"] = Path.GetFileName(path),
        ["frames"] = frames,
        ["bytes"] = new FileInfo(path).Length,
        ["duration_s"] = Math.Round((clock.NowUs() - startedUs) / 1_000_000.0, 1),
        ["marks"] = new JsonArray(marks.Take(RecordingFiles.MarkListMax)
            .Select(m => (JsonNode)new JsonObject { ["t"] = m.T, ["label"] = m.Label }).ToArray()),
    };
}

/// <summary>
/// Writes already captured frames (from the ring buffer) to a new file.
/// </summary>
public static class FrameExport
{
    /// <summary>
    /// Writes the packet frames of <paramref name="frames"/> to a stream; markers become packet comments.
    /// All packet frames must be of the same kind. Returns the kind, the packet count and the markers.
    /// </summary>
    public static (string Kind, int Count, List<(long T, string Label)> Marks) WriteTo(Stream output, IReadOnlyList<Frame> frames,
        string format, string application = StudioInfo.Name)
    {
        var kind = CheckKind(frames);
        var writer = RecordingFiles.CreateWriter(output, format, RecordingFiles.LinkType(kind), application);
        var marks = new List<(long, string)>();
        string? comment = null;
        var count = 0;
        foreach (var frame in frames)
        {
            if (frame.Kind == FrameKinds.Mark)
            {
                marks.Add((frame.TMs, frame.Label ?? ""));
                comment = Recorder.JoinComment(comment, frame.Label ?? "");
            }
            else if (frame.Kind == kind)
            {
                writer.WritePacket(frame.TsUs, FramePackets.Payload(frame)!, comment);
                comment = null;
                count++;
            }
        }

        return (kind, count, marks);
    }

    private static string CheckKind(IReadOnlyList<Frame> frames)
    {
        var kinds = frames.Where(f => f.Kind is FrameKinds.Ble or FrameKinds.Xn).Select(f => f.Kind).Distinct().ToList();
        return kinds.Count switch
        {
            0 => throw new RecordingException("no packets to save (empty buffer or filter matches nothing)"),
            > 1 => throw new RecordingException("buffer holds both BLE and XN297L frames; add a 'kind' to the filter"),
            _ => kinds[0],
        };
    }

    /// <summary>
    /// Writes <paramref name="frames"/> to a new file in <paramref name="directory"/> and returns the result summary.
    /// </summary>
    public static JsonObject Export(string directory, string name, IReadOnlyList<Frame> frames, string format,
        IClock clock, string application = StudioInfo.Name)
    {
        RecordingFiles.CheckFormat(format);
        CheckKind(frames); // validate before creating the file
        var startedUs = clock.NowUs();
        var (path, stream) = RecordingFiles.Create(directory, name, format, clock);
        int count;
        List<(long T, string Label)> marks;
        using (stream)
        {
            (_, count, marks) = WriteTo(stream, frames, format, application);
        }

        return Recorder.Result(path, count, startedUs, marks, clock);
    }
}
