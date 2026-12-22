// Tests of the live recorder and the buffer export: file naming, safety rules, counts.

using BleSnifferStudio.Model;
using BleSnifferStudio.Recording;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Clock that stands still unless advanced.
/// </summary>
internal sealed class FixedClock(long nowUs) : IClock
{
    private long _now = nowUs;

    public long NowUs() => _now;

    public void Advance(long us) => _now += us;
}

/// <summary>
/// Recording behaviour with real files in a temporary directory.
/// </summary>
public sealed class RecordingTests : IDisposable
{
    // 2023-11-14T22:13:20.123Z
    private const long Now = 1_700_000_000_123_456;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bss-test-" + Guid.NewGuid().ToString("N"));
    private readonly FixedClock _clock = new(Now);

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static List<Frame> BleFrames() => StreamReplay.Run("stream-ble.json").Frames;

    /// <summary>
    /// File name carries the UTC stamp with milliseconds, repeated names get a numeric suffix, nothing is overwritten.
    /// </summary>
    [Fact]
    public void FileNamesAreUniqueAndNeverOverwritten()
    {
        var recorder = new Recorder(_dir, _clock);
        var first = recorder.Start("test", FrameKinds.Ble);
        Assert.Equal("test-20231114T221320123.pcapng", first["file"]!.GetValue<string>());
        recorder.Stop();
        var second = recorder.Start("test", FrameKinds.Ble, "pcap");
        Assert.Equal("test-20231114T221320123.pcap", second["file"]!.GetValue<string>());
        recorder.Stop();
        var third = recorder.Start("test", FrameKinds.Ble);
        Assert.Equal("test-20231114T221320123-1.pcapng", third["file"]!.GetValue<string>());
        recorder.Stop();
        Assert.Equal(3, Directory.GetFiles(_dir).Length);
    }

    /// <summary>
    /// Unsafe names and formats are rejected.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(".hidden")]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData("a\nb")]
    public void UnsafeNamesAreRejected(string name)
    {
        var recorder = new Recorder(_dir, _clock);
        Assert.Throws<RecordingException>(() => recorder.Start(name, FrameKinds.Ble));
        Assert.Throws<RecordingException>(() => recorder.Start("ok", FrameKinds.Ble, "zip"));
    }

    /// <summary>
    /// A recording counts packets, keeps markers as comments and reports the summary on stop.
    /// </summary>
    [Fact]
    public void RecordingCountsFramesAndMarks()
    {
        var recorder = new Recorder(_dir, _clock);
        recorder.Start("live", FrameKinds.Ble);
        foreach (var f in BleFrames())
        {
            recorder.Write(f);
        }

        Assert.NotNull(recorder.Status());
        _clock.Advance(2_500_000);
        var result = recorder.Stop();
        Assert.Null(recorder.Status());
        Assert.Equal(13, result["frames"]!.GetValue<int>());
        Assert.Equal(2.5, result["duration_s"]!.GetValue<double>());
        Assert.Equal(2, result["marks"]!.AsArray().Count);
        Assert.Equal(new FileInfo(result["path"]!.GetValue<string>()).Length, result["bytes"]!.GetValue<long>());
        Assert.Single(recorder.List().AsArray());
        Assert.Throws<RecordingException>(() => recorder.Stop());
    }

    /// <summary>
    /// Only one recording at a time.
    /// </summary>
    [Fact]
    public void SecondStartFails()
    {
        var recorder = new Recorder(_dir, _clock);
        recorder.Start("a", FrameKinds.Ble);
        var ex = Assert.Throws<RecordingException>(() => recorder.Start("b", FrameKinds.Ble));
        Assert.StartsWith("already recording to a-", ex.Message);
        recorder.Stop();
    }

    /// <summary>
    /// Exporting a buffer with both kinds needs a kind filter; an empty selection is an error.
    /// </summary>
    [Fact]
    public void ExportChecksKinds()
    {
        var mixed = BleFrames().Concat(StreamReplay.Run("stream-xn.json").Frames).ToList();
        var ex = Assert.Throws<RecordingException>(() => FrameExport.Export(_dir, "x", mixed, "pcapng", _clock));
        Assert.Contains("add a 'kind' to the filter", ex.Message);
        Assert.Throws<RecordingException>(() => FrameExport.Export(_dir, "x", [], "pcapng", _clock));
        Assert.False(Directory.Exists(_dir) && Directory.GetFiles(_dir).Length > 0);
        var ok = FrameExport.Export(_dir, "x", BleFrames(), "pcapng", _clock);
        Assert.Equal(13, ok["frames"]!.GetValue<int>());
    }

    /// <summary>
    /// A new directory is created on demand and listing a missing directory gives an empty list.
    /// </summary>
    [Fact]
    public void MissingDirectoryIsHandled()
    {
        var recorder = new Recorder(Path.Combine(_dir, "nested"), _clock);
        Assert.Empty(recorder.List());
        recorder.Start("x", FrameKinds.Xn);
        recorder.Stop();
        Assert.Single(recorder.List());
    }
}
