using BlazorFlow.Execution;

namespace BlazorFlow.Tests;

public class ExecutionCacheTests
{
    private sealed class SyncHandle(string id) : IDisposable
    {
        public string Id { get; } = id;
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private sealed class AsyncHandle(string id) : IAsyncDisposable
    {
        public string Id { get; } = id;
        public int AsyncDisposeCount { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await Task.Yield();
            AsyncDisposeCount++;
        }
    }

    [Fact]
    public async Task SetAndRetrieveOutputs_TracksValidityAndNotifiesListeners()
    {
        await using var cache = new ExecutionCache();
        var updatedIds = new List<string>();
        cache.NodeOutputUpdated += id => updatedIds.Add(id);

        await cache.SetNodeOutputsAsync("n1", new Dictionary<string, object?> { ["p1"] = 42, ["p2"] = "ok" });

        Assert.True(cache.HasNodeResult("n1"));
        Assert.True(cache.IsNodeValid("n1"));
        Assert.Equal(1, cache.CachedNodeCount);
        Assert.Equal(2, cache.CachedPortCount);
        Assert.True(cache.TryGetOutput<int>("n1", "p1", out var num));
        Assert.Equal(42, num);
        Assert.True(cache.TryGetOutput<string>("n1", "p2", out var text));
        Assert.Equal("ok", text);
        Assert.Equal(["n1"], updatedIds);

        // Invalidate without disposing keeps last preview value readable
        await cache.InvalidateNodeAsync("n1", disposeOutputs: false);
        Assert.False(cache.IsNodeValid("n1"));
        Assert.True(cache.TryGetOutput<int>("n1", "p1", out var staleNum));
        Assert.Equal(42, staleNum);
    }

    [Fact]
    public async Task DeterministicDisposal_DisposesSyncAndAsyncHandlesOnReplaceRemoveAndClear()
    {
        var cache = new ExecutionCache();
        var h1 = new SyncHandle("h1");
        var h2 = new AsyncHandle("h2");
        var h3 = new SyncHandle("h3");

        await cache.SetNodeOutputsAsync("n1", new Dictionary<string, object?> { ["out"] = h1 });
        Assert.Equal(0, h1.DisposeCount);

        // Replacing with the exact same reference must NOT dispose it
        await cache.SetNodeOutputsAsync("n1", new Dictionary<string, object?> { ["out"] = h1 });
        Assert.Equal(0, h1.DisposeCount);

        // Replacing with a new handle disposes the old one
        await cache.SetNodeOutputsAsync("n1", new Dictionary<string, object?> { ["out"] = h2 });
        Assert.Equal(1, h1.DisposeCount);
        Assert.Equal(0, h2.AsyncDisposeCount);

        // Removing a node disposes its async handle
        await cache.RemoveNodeAsync("n1");
        Assert.Equal(1, h2.AsyncDisposeCount);

        // ClearAsync disposes remaining handles
        await cache.SetNodeOutputsAsync("n2", new Dictionary<string, object?> { ["out"] = h3 });
        await cache.ClearAsync();
        Assert.Equal(1, h3.DisposeCount);
        Assert.Equal(0, cache.CachedNodeCount);
    }

    [Fact]
    public async Task SharedHandleAcrossPassthroughNode_IsOnlyDisposedWhenLastReferenceIsEvicted()
    {
        await using var cache = new ExecutionCache();
        var sharedTexture = new SyncHandle("gpu-tex-1");

        await cache.SetNodeOutputsAsync("source", new Dictionary<string, object?> { ["img"] = sharedTexture });
        await cache.SetNodeOutputsAsync("passthrough", new Dictionary<string, object?> { ["img"] = sharedTexture });

        // Removing passthrough must NOT dispose sharedTexture because 'source' still owns a reference
        await cache.RemoveNodeAsync("passthrough");
        Assert.Equal(0, sharedTexture.DisposeCount);

        // Now removing 'source' drops the last reference -> disposes once
        await cache.RemoveNodeAsync("source");
        Assert.Equal(1, sharedTexture.DisposeCount);
    }
}
