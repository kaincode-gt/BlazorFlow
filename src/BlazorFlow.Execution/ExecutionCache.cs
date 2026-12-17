using System.Runtime.CompilerServices;

namespace BlazorFlow.Execution;

/// <summary>
/// Per-port output cache storing the latest computed values or lightweight resource handles for each node.
/// Deterministically invokes <see cref="IAsyncDisposable"/> / <see cref="IDisposable"/> when cached handles
/// are replaced, evicted, or cleared—while ensuring shared handles still referenced by other entries are not prematurely disposed.
/// </summary>
public sealed class ExecutionCache : IAsyncDisposable, IDisposable
{
    private sealed class CachedNodeEntry
    {
        public Dictionary<string, object?> Outputs { get; set; } = new(StringComparer.Ordinal);
        public bool IsValid { get; set; }
    }

    private readonly object _sync = new();
    private readonly Dictionary<string, CachedNodeEntry> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// Raised whenever a node's cached outputs are updated or removed (useful for Layer 4 Preview Panels).
    /// </summary>
    public event Action<string>? NodeOutputUpdated;

    public int CachedNodeCount
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public int CachedPortCount
    {
        get
        {
            lock (_sync)
            {
                var total = 0;
                foreach (var entry in _entries.Values)
                {
                    total += entry.Outputs.Count;
                }
                return total;
            }
        }
    }

    public bool HasNodeResult(string nodeId)
    {
        if (string.IsNullOrEmpty(nodeId)) return false;
        lock (_sync)
        {
            return _entries.ContainsKey(nodeId);
        }
    }

    public bool IsNodeValid(string nodeId)
    {
        if (string.IsNullOrEmpty(nodeId)) return false;
        lock (_sync)
        {
            return _entries.TryGetValue(nodeId, out var entry) && entry.IsValid;
        }
    }

    public bool TryGetOutput(string nodeId, string portId, out object? value)
    {
        if (!string.IsNullOrEmpty(nodeId) && !string.IsNullOrEmpty(portId))
        {
            lock (_sync)
            {
                if (_entries.TryGetValue(nodeId, out var entry) &&
                    entry.Outputs.TryGetValue(portId, out value))
                {
                    return true;
                }
            }
        }

        value = null;
        return false;
    }

    public bool TryGetOutput<T>(string nodeId, string portId, out T? value)
    {
        if (TryGetOutput(nodeId, portId, out var raw))
        {
            if (raw is T typed)
            {
                value = typed;
                return true;
            }

            if (raw is null && default(T) is null)
            {
                value = default;
                return true;
            }
        }

        value = default;
        return false;
    }

    public IReadOnlyDictionary<string, object?>? GetNodeOutputs(string nodeId)
    {
        if (string.IsNullOrEmpty(nodeId)) return null;
        lock (_sync)
        {
            if (!_entries.TryGetValue(nodeId, out var entry))
            {
                return null;
            }

            return new Dictionary<string, object?>(entry.Outputs, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Stores fresh outputs for <paramref name="nodeId"/>, marks it valid, and deterministically disposes
    /// any previous disposable handles that are no longer referenced anywhere in the cache.
    /// </summary>
    public async ValueTask SetNodeOutputsAsync(string nodeId, IReadOnlyDictionary<string, object?> outputs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        ArgumentNullException.ThrowIfNull(outputs);

        List<object>? toDispose = null;

        lock (_sync)
        {
            var nextOutputs = new Dictionary<string, object?>(outputs.Count, StringComparer.Ordinal);
            foreach (var kvp in outputs)
            {
                nextOutputs[kvp.Key] = kvp.Value;
            }

            if (_entries.TryGetValue(nodeId, out var existing))
            {
                var previousValues = existing.Outputs.Values.ToArray();
                existing.Outputs = nextOutputs;
                existing.IsValid = true;
                toDispose = CollectUnreferencedDisposablesLocked(previousValues);
            }
            else
            {
                _entries[nodeId] = new CachedNodeEntry
                {
                    Outputs = nextOutputs,
                    IsValid = true
                };
            }
        }

        if (toDispose is not null)
        {
            await DisposeAllAsync(toDispose).ConfigureAwait(false);
        }

        NodeOutputUpdated?.Invoke(nodeId);
    }

    /// <summary>
    /// Marks a node's cached entry as invalid/stale. When <paramref name="disposeOutputs"/> is <c>false</c>,
    /// the last output stays readable (for uninterrupted previews) until recomputed; when <c>true</c>,
    /// outputs are cleared and unreferenced disposable handles are released immediately.
    /// </summary>
    public async ValueTask InvalidateNodeAsync(string nodeId, bool disposeOutputs = false)
    {
        if (string.IsNullOrEmpty(nodeId)) return;

        List<object>? toDispose = null;
        var notified = false;

        lock (_sync)
        {
            if (!_entries.TryGetValue(nodeId, out var entry))
            {
                return;
            }

            entry.IsValid = false;
            if (disposeOutputs && entry.Outputs.Count > 0)
            {
                var previousValues = entry.Outputs.Values.ToArray();
                entry.Outputs.Clear();
                toDispose = CollectUnreferencedDisposablesLocked(previousValues);
                notified = true;
            }
        }

        if (toDispose is not null)
        {
            await DisposeAllAsync(toDispose).ConfigureAwait(false);
        }

        if (notified)
        {
            NodeOutputUpdated?.Invoke(nodeId);
        }
    }

    /// <summary>
    /// Removes a deleted node from the cache and deterministically disposes any unreferenced handles it owned.
    /// </summary>
    public async ValueTask RemoveNodeAsync(string nodeId)
    {
        if (string.IsNullOrEmpty(nodeId)) return;

        List<object>? toDispose = null;
        var removed = false;

        lock (_sync)
        {
            if (_entries.Remove(nodeId, out var entry))
            {
                removed = true;
                if (entry.Outputs.Count > 0)
                {
                    toDispose = CollectUnreferencedDisposablesLocked(entry.Outputs.Values);
                }
            }
        }

        if (toDispose is not null)
        {
            await DisposeAllAsync(toDispose).ConfigureAwait(false);
        }

        if (removed)
        {
            NodeOutputUpdated?.Invoke(nodeId);
        }
    }

    /// <summary>
    /// Clears every cached entry and deterministically disposes all unique <see cref="IAsyncDisposable"/> / <see cref="IDisposable"/> handles.
    /// </summary>
    public async ValueTask ClearAsync()
    {
        List<object>? toDispose = null;
        string[] removedIds;

        lock (_sync)
        {
            if (_entries.Count == 0)
            {
                return;
            }

            removedIds = _entries.Keys.ToArray();
            var unique = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var entry in _entries.Values)
            {
                foreach (var val in entry.Outputs.Values)
                {
                    if (val is IAsyncDisposable or IDisposable && unique.Add(val))
                    {
                        toDispose ??= [];
                        toDispose.Add(val);
                    }
                }
            }

            _entries.Clear();
        }

        if (toDispose is not null)
        {
            await DisposeAllAsync(toDispose).ConfigureAwait(false);
        }

        foreach (var id in removedIds)
        {
            NodeOutputUpdated?.Invoke(id);
        }
    }

    public ValueTask DisposeAsync() => ClearAsync();

    public void Dispose()
    {
        List<object>? toDispose = null;

        lock (_sync)
        {
            if (_entries.Count == 0)
            {
                return;
            }

            var unique = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var entry in _entries.Values)
            {
                foreach (var val in entry.Outputs.Values)
                {
                    if (val is IDisposable && unique.Add(val))
                    {
                        toDispose ??= [];
                        toDispose.Add(val);
                    }
                }
            }

            _entries.Clear();
        }

        if (toDispose is not null)
        {
            foreach (var item in toDispose)
            {
                if (item is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
        }
    }

    private List<object>? CollectUnreferencedDisposablesLocked(IEnumerable<object?> candidates)
    {
        HashSet<object>? uniqueCandidates = null;
        foreach (var candidate in candidates)
        {
            if (candidate is IAsyncDisposable or IDisposable)
            {
                uniqueCandidates ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
                uniqueCandidates.Add(candidate);
            }
        }

        if (uniqueCandidates is null || uniqueCandidates.Count == 0)
        {
            return null;
        }

        // Remove any handle still referenced by another remaining cache entry (e.g., passthrough nodes)
        foreach (var entry in _entries.Values)
        {
            foreach (var liveValue in entry.Outputs.Values)
            {
                if (liveValue is not null)
                {
                    uniqueCandidates.Remove(liveValue);
                    if (uniqueCandidates.Count == 0)
                    {
                        return null;
                    }
                }
            }
        }

        return uniqueCandidates.ToList();
    }

    private static async ValueTask DisposeAllAsync(List<object> items)
    {
        foreach (var item in items)
        {
            if (item is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
            else if (item is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
