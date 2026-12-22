// Runs the chain of dissectors for one frame and contains their failures.
//
// The pipeline is the only place that calls dissectors. A dissector that throws is replaced by an error node
// (exception type only, no stack trace), logged once, counted, and after 20 failures within a minute switched off
// until restart. The chain length is bounded so a table cycle cannot loop.

using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Counters of the dissection layer.
/// </summary>
/// <param name="Dissectors">Registered dissectors.</param>
/// <param name="Errors">Dissector failures so far.</param>
/// <param name="Disabled">Ids of dissectors that were switched off after repeated failures.</param>
public sealed record PipelineStats(int Dissectors, long Errors, IReadOnlyList<string> Disabled);

/// <summary>
/// Drives dissection of single frames.
/// </summary>
public sealed class DissectionPipeline
{
    private const int MaxChain = 16;
    private const int ErrorsToDisable = 20;
    private const long ErrorWindowUs = 60_000_000;

    private readonly DissectorRegistry _registry;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly object _errorLock = new();
    private readonly Dictionary<string, Queue<long>> _errorTimes = [];
    private readonly HashSet<string> _disabled = [];
    private readonly HashSet<string> _logged = [];
    private long _errors;

    /// <summary>
    /// Creates the pipeline.
    /// </summary>
    public DissectionPipeline(DissectorRegistry registry, IClock clock, ILogger log, Budget? budget = null, bool strict = false)
    {
        _registry = registry;
        _clock = clock;
        _log = log;
        Budget = budget ?? Budget.Default;
        Strict = strict;
    }

    /// <summary>
    /// Limits applied to every result.
    /// </summary>
    public Budget Budget { get; }

    /// <summary>
    /// Strict mode of the tree builders (tests).
    /// </summary>
    public bool Strict { get; }

    /// <summary>
    /// The registry the pipeline selects from.
    /// </summary>
    public DissectorRegistry Registry => _registry;

    /// <summary>
    /// Counters for the status page.
    /// </summary>
    public PipelineStats Stats()
    {
        lock (_errorLock)
        {
            return new PipelineStats(_registry.All.Count, _errors, [.. _disabled]);
        }
    }

    /// <summary>
    /// Dissects <paramref name="data"/> starting with the dissector registered for <paramref name="table"/> / <paramref name="key"/>.
    /// </summary>
    public DissectedFrame Dissect(long seq, byte[] data, DissectContext context, string table, string key)
    {
        var tree = new FieldTreeBuilder(data.Length, Budget, Strict);
        var input = new DissectInput(0, data, 0, data.Length, context);
        NextLayer? next = new NextLayer(table, key, 0, 0, data.Length);
        for (var hops = 0; next is { } n; hops++)
        {
            var bytes = n.Buffer == 0 ? (ReadOnlyMemory<byte>)data : tree.BufferBytes(n.Buffer);
            input = new DissectInput(n.Buffer, bytes, n.Offset, n.Length, context);
            var chosen = _registry.Select(n.Table, n.Key, input);
            if (chosen is null)
            {
                if (n.Required && n.Length > 0)
                {
                    tree.Add($"Undissected data ({n.Length} bytes)", "data.undissected", FieldValue.OfBytes(bytes.Slice(n.Offset, n.Length)),
                        null, new ByteRange(n.Buffer, n.Offset, n.Length));
                }

                break;
            }

            next = hops >= MaxChain ? null : Run(chosen, input, tree);
        }

        return tree.Build(data, seq);
    }

    // Calls one dissector with failure containment; returns the next layer.
    private NextLayer? Run(Selection chosen, in DissectInput input, FieldTreeBuilder tree)
    {
        var id = chosen.Dissector.Info.Id;
        lock (_errorLock)
        {
            if (_disabled.Contains(id))
            {
                tree.Add($"{chosen.Dissector.Info.Name} is switched off after repeated errors", null, default, null, null, 0, NodeFlags.Error);
                return null;
            }
        }

        try
        {
            var result = chosen.Dissector.Dissect(input, tree);
            if (chosen.Confidence == Confidence.Weak)
            {
                tree.Note($"{chosen.Dissector.Info.Name}: recognised by heuristic only", NodeFlags.Inferred);
            }

            return result.Next;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Fail(id, ex);
            tree.Add($"{chosen.Dissector.Info.Name}: dissector error ({ex.GetType().Name})", null, default, null, null, 0, NodeFlags.Error);
            return null;
        }
    }

    // Counts a failure, logs it once per dissector and disables repeat offenders.
    private void Fail(string id, Exception ex)
    {
        var first = false;
        var disable = false;
        lock (_errorLock)
        {
            _errors++;
            first = _logged.Add(id);
            var now = _clock.NowUs();
            if (!_errorTimes.TryGetValue(id, out var times))
            {
                _errorTimes[id] = times = new Queue<long>();
            }

            times.Enqueue(now);
            while (times.Count > 0 && now - times.Peek() > ErrorWindowUs)
            {
                times.Dequeue();
            }

            if (times.Count >= ErrorsToDisable && _disabled.Add(id))
            {
                disable = true;
            }
        }

        if (first)
        {
            _log.LogError(ex, "dissector {Id} failed; further failures of it are counted but not logged", id);
        }

        if (disable)
        {
            _log.LogError("dissector {Id} switched off after {Count} failures within a minute", id, ErrorsToDisable);
        }
    }
}
