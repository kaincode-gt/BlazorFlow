using System.Diagnostics;
using BlazorFlow.Core.Algorithms;
using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Execution;

/// <summary>
/// Domain-agnostic DAG execution engine for BlazorFlow supporting:
/// <list type="bullet">
///   <item>Per-port caching with deterministic handle disposal (<see cref="ExecutionCache"/>)</item>
///   <item>Downstream dirty propagation (<see cref="DirtyPropagator"/>)</item>
///   <item>Automatic (reactive + debounced + cooperative cancellation), Manual, and Step-by-Step modes</item>
///   <item>Live observability events and optional synchronization with <see cref="FlowController"/> visual states</item>
/// </list>
/// </summary>
public sealed class FlowExecutionEngine : IAsyncDisposable
{
    private readonly record struct EdgeSignature(
        string SourceNodeId,
        string SourcePortId,
        string TargetNodeId,
        string TargetPortId);

    private static readonly IReadOnlyDictionary<string, object?> EmptyProperties =
        new Dictionary<string, object?>(StringComparer.Ordinal);

    private readonly SemaphoreSlim _executionGate = new(1, 1);
    private readonly object _stateLock = new();
    private readonly HashSet<string> _dirtyNodeIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _nodeDirtyVersions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _knownNodeIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EdgeSignature> _knownEdges = new(StringComparer.Ordinal);
    private readonly List<Task> _pendingBackgroundTasks = [];
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly bool _ownsCache;

    private CancellationTokenSource? _activeRunCts;
    private CancellationTokenSource? _autoRunCts;
    private Task? _currentAutoRunTask;
    private ExecutionMode _mode;
    private bool _suppressGraphChanged;
    private bool _isDisposed;

    public FlowController Controller { get; }
    public FlowGraph Graph => Controller.Graph;
    public NodeExecutorRegistry Registry { get; }
    public ExecutionCache Cache { get; }
    public FlowExecutionOptions Options { get; }

    public ExecutionMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            Options.Mode = value;

            if (_mode == ExecutionMode.Auto && HasPendingDirtyNodes())
            {
                ScheduleAutoRun();
            }
            else if (_mode != ExecutionMode.Auto)
            {
                CancelPendingAutoRun();
            }
        }
    }

    public bool IsRunning { get; private set; }

    public IReadOnlySet<string> DirtyNodeIds
    {
        get
        {
            lock (_stateLock)
            {
                return new HashSet<string>(_dirtyNodeIds, StringComparer.Ordinal);
            }
        }
    }

    public event Action<NodeExecutionEventArgs>? NodeStarted;
    public event Action<NodeProgressEventArgs>? NodeProgress;
    public event Action<NodeCompletedEventArgs>? NodeCompleted;
    public event Action<NodeFailedEventArgs>? NodeFailed;
    public event Action<ExecutionRunSummary>? ExecutionCompleted;

    public FlowExecutionEngine(
        FlowController controller,
        NodeExecutorRegistry registry,
        FlowExecutionOptions? options = null,
        ExecutionCache? cache = null)
    {
        Controller = controller ?? throw new ArgumentNullException(nameof(controller));
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
        Options = options ?? new FlowExecutionOptions();
        _ownsCache = cache is null;
        Cache = cache ?? new ExecutionCache();
        _mode = Options.Mode;

        SnapshotTopologyLocked();
        foreach (var node in Graph.Nodes)
        {
            _dirtyNodeIds.Add(node.Id);
        }

        Controller.NodeDataChanged += HandleControllerNodeDataChanged;
        Controller.GraphChanged += HandleControllerGraphChanged;
    }

    /// <summary>
    /// Marks <paramref name="nodeId"/> and all its downstream descendants as dirty (<see cref="NodeExecutionState.Stale"/>).
    /// In <see cref="ExecutionMode.Auto"/>, schedules a debounced re-execution and cooperatively cancels any in-flight auto-run.
    /// </summary>
    public IReadOnlySet<string> MarkDirty(string nodeId)
        => string.IsNullOrEmpty(nodeId)
            ? new HashSet<string>(StringComparer.Ordinal)
            : MarkDirty([nodeId]);

    /// <summary>
    /// Marks <paramref name="nodeIds"/> and all their downstream descendants as dirty (<see cref="NodeExecutionState.Stale"/>).
    /// </summary>
    public IReadOnlySet<string> MarkDirty(IEnumerable<string> nodeIds)
    {
        ArgumentNullException.ThrowIfNull(nodeIds);
        if (_isDisposed) return new HashSet<string>(StringComparer.Ordinal);

        var affected = DirtyPropagator.GetDescendants(Graph, nodeIds, includeRoots: true);
        if (affected.Count == 0)
        {
            return affected;
        }

        lock (_stateLock)
        {
            foreach (var id in affected)
            {
                _dirtyNodeIds.Add(id);
                _nodeDirtyVersions[id] = _nodeDirtyVersions.TryGetValue(id, out var v) ? v + 1 : 1;
            }
        }

        foreach (var id in affected)
        {
            TrackBackgroundTask(Cache.InvalidateNodeAsync(id, disposeOutputs: false).AsTask());
        }

        if (Options.SyncControllerVisualState)
        {
            WithSuppressedGraphChanged(() =>
            {
                Controller.RunBatch(() =>
                {
                    foreach (var id in affected)
                    {
                        Controller.SetNodeExecutionState(id, NodeExecutionState.Stale, progress: null);
                    }
                });
            });
        }

        if (_mode == ExecutionMode.Auto)
        {
            ScheduleAutoRun();
        }

        return affected;
    }

    /// <summary>
    /// Marks every node in the graph dirty so the next run recomputes all nodes.
    /// </summary>
    public void MarkAllDirty()
    {
        if (_isDisposed || Graph.Nodes.Count == 0) return;
        MarkDirty(Graph.Nodes.Select(n => n.Id).ToArray());
    }

    /// <summary>
    /// Executes the graph in topological order. When <paramref name="forceRecompute"/> is <c>false</c>,
    /// branches with valid cached outputs are reused without re-executing.
    /// </summary>
    public Task<ExecutionRunSummary> RunAllAsync(
        bool forceRecompute = false,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken cancellationToken = default)
    {
        CancelPendingAutoRun();
        return ExecuteSubsetAsync(
            scopeNodeIds: null,
            forceRecompute: forceRecompute,
            properties: properties,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Executes only dirty or uncached nodes (and their dirty descendants) in topological order.
    /// </summary>
    public Task<ExecutionRunSummary> RunDirtyAsync(
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken cancellationToken = default)
    {
        CancelPendingAutoRun();
        return ExecuteSubsetAsync(
            scopeNodeIds: null,
            forceRecompute: false,
            properties: properties,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Executes only the upstream dependency cone required to compute <paramref name="targetNodeId"/>,
    /// reusing valid cached upstream outputs and leaving unrelated branches untouched.
    /// </summary>
    public Task<ExecutionRunSummary> RunToNodeAsync(
        string targetNodeId,
        bool forceRecompute = false,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetNodeId);
        if (!Graph.TryGetNode(targetNodeId, out _))
        {
            throw new KeyNotFoundException($"Node '{targetNodeId}' does not exist in the graph.");
        }

        CancelPendingAutoRun();
        var ancestors = DirtyPropagator.GetAncestors(Graph, [targetNodeId], includeTargets: true);
        return ExecuteSubsetAsync(
            scopeNodeIds: ancestors,
            forceRecompute: forceRecompute,
            properties: properties,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Executes the next single dirty or uncached node in topological order, reusing cached predecessor outputs.
    /// Ideal for interactive step-by-step debugging.
    /// </summary>
    public async Task<StepExecutionResult> StepNextAsync(
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        CancelPendingAutoRun();

        await FlushBackgroundTasksAsync().ConfigureAwait(false);
        await _executionGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token);
        lock (_stateLock)
        {
            _activeRunCts = linkedCts;
        }

        IsRunning = true;
        try
        {
            var sort = TopologicalSorter.Sort(Graph);
            if (!sort.IsAcyclic)
            {
                return new StepExecutionResult(
                    Executed: false,
                    NodeId: null,
                    State: NodeExecutionState.Error,
                    HasMoreSteps: false,
                    RemainingCount: 0,
                    Error: new InvalidOperationException("Cannot step through a graph that contains a cycle."));
            }

            var pending = new List<string>();
            foreach (var nodeId in sort.OrderedNodeIds)
            {
                if (NeedsExecution(nodeId))
                {
                    pending.Add(nodeId);
                }
            }

            if (pending.Count == 0)
            {
                return new StepExecutionResult(
                    Executed: false,
                    NodeId: null,
                    State: NodeExecutionState.Idle,
                    HasMoreSteps: false,
                    RemainingCount: 0);
            }

            var nextNodeId = pending[0];
            var remainingAfter = Math.Max(0, pending.Count - 1);
            var effectiveProps = properties ?? EmptyProperties;

            var outcome = await ExecuteSingleNodeAsync(nextNodeId, effectiveProps, linkedCts.Token)
                .ConfigureAwait(false);

            return new StepExecutionResult(
                Executed: true,
                NodeId: nextNodeId,
                State: outcome.FinalState,
                HasMoreSteps: remainingAfter > 0,
                RemainingCount: remainingAfter,
                Error: outcome.Error);
        }
        finally
        {
            IsRunning = false;
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeRunCts, linkedCts))
                {
                    _activeRunCts = null;
                }
            }
            _executionGate.Release();
        }
    }

    /// <summary>
    /// Cooperatively cancels any active execution run or pending debounced automatic run.
    /// </summary>
    public void CancelCurrentRun()
    {
        CancellationTokenSource? activeCts;
        CancellationTokenSource? autoCts;

        lock (_stateLock)
        {
            activeCts = _activeRunCts;
            autoCts = _autoRunCts;
            _autoRunCts = null;
        }

        SafeCancel(autoCts);
        SafeCancel(activeCts);
    }

    /// <summary>
    /// Cancels any active run, clears <see cref="ExecutionCache"/> (disposing cached handles),
    /// resets visual execution states to <see cref="NodeExecutionState.Idle"/>, and marks all nodes uncomputed.
    /// </summary>
    public async ValueTask ResetAsync()
    {
        CancelCurrentRun();
        await FlushBackgroundTasksAsync().ConfigureAwait(false);

        await _executionGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Cache.ClearAsync().ConfigureAwait(false);

            lock (_stateLock)
            {
                _dirtyNodeIds.Clear();
                foreach (var node in Graph.Nodes)
                {
                    _dirtyNodeIds.Add(node.Id);
                }
            }

            if (Options.SyncControllerVisualState)
            {
                WithSuppressedGraphChanged(() => Controller.ResetExecutionStates());
            }
        }
        finally
        {
            _executionGate.Release();
        }
    }

    /// <summary>
    /// Waits until any pending debounced automatic execution, active run, and cache cleanup tasks have finished.
    /// </summary>
    public async Task WaitForIdleAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task? autoTask;
            lock (_stateLock)
            {
                autoTask = _currentAutoRunTask;
            }

            if (autoTask is not null && !autoTask.IsCompleted)
            {
                await autoTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            await FlushBackgroundTasksAsync().ConfigureAwait(false);

            await _executionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            _executionGate.Release();

            lock (_stateLock)
            {
                if (_currentAutoRunTask is null || _currentAutoRunTask.IsCompleted)
                {
                    return;
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        Controller.NodeDataChanged -= HandleControllerNodeDataChanged;
        Controller.GraphChanged -= HandleControllerGraphChanged;

        CancelCurrentRun();
        SafeCancel(_disposeCts);

        Task? autoTask;
        lock (_stateLock)
        {
            autoTask = _currentAutoRunTask;
        }

        if (autoTask is not null)
        {
            try
            {
                await autoTask.ConfigureAwait(false);
            }
            catch
            {
                // Ignore cancellation during teardown
            }
        }

        await FlushBackgroundTasksAsync().ConfigureAwait(false);

        if (_ownsCache)
        {
            await Cache.DisposeAsync().ConfigureAwait(false);
        }

        _disposeCts.Dispose();
        _executionGate.Dispose();
    }

    private async Task<ExecutionRunSummary> ExecuteSubsetAsync(
        HashSet<string>? scopeNodeIds,
        bool forceRecompute,
        IReadOnlyDictionary<string, object?>? properties,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        var stopwatch = Stopwatch.StartNew();
        await FlushBackgroundTasksAsync().ConfigureAwait(false);
        await _executionGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token);
        lock (_stateLock)
        {
            _activeRunCts = linkedCts;
        }

        IsRunning = true;
        var executed = new List<string>();
        var cached = new List<string>();
        var failed = new List<string>();
        var skipped = new List<string>();

        try
        {
            var sort = TopologicalSorter.Sort(Graph);
            if (!sort.IsAcyclic)
            {
                stopwatch.Stop();
                var cycleSummary = new ExecutionRunSummary(
                    ExecutionRunStatus.CycleDetected,
                    executed,
                    cached,
                    failed,
                    skipped,
                    stopwatch.Elapsed,
                    sort.CycleNodeIds);
                ExecutionCompleted?.Invoke(cycleSummary);
                return cycleSummary;
            }

            if (forceRecompute)
            {
                lock (_stateLock)
                {
                    foreach (var id in sort.OrderedNodeIds)
                    {
                        if (scopeNodeIds is null || scopeNodeIds.Contains(id))
                        {
                            _dirtyNodeIds.Add(id);
                        }
                    }
                }
            }

            var toRun = new List<string>();
            foreach (var nodeId in sort.OrderedNodeIds)
            {
                if (scopeNodeIds is not null && !scopeNodeIds.Contains(nodeId))
                {
                    continue;
                }

                if (forceRecompute || NeedsExecution(nodeId))
                {
                    toRun.Add(nodeId);
                }
                else
                {
                    cached.Add(nodeId);
                }
            }

            if (toRun.Count == 0)
            {
                stopwatch.Stop();
                var noopSummary = new ExecutionRunSummary(
                    ExecutionRunStatus.Completed,
                    executed,
                    cached,
                    failed,
                    skipped,
                    stopwatch.Elapsed);
                ExecutionCompleted?.Invoke(noopSummary);
                return noopSummary;
            }

            if (Options.SyncControllerVisualState)
            {
                WithSuppressedGraphChanged(() =>
                {
                    Controller.RunBatch(() =>
                    {
                        foreach (var id in toRun)
                        {
                            Controller.SetNodeExecutionState(id, NodeExecutionState.Queued, progress: null);
                        }
                    });
                });
            }

            var effectiveProps = properties ?? EmptyProperties;
            var blockedDescendants = new HashSet<string>(StringComparer.Ordinal);
            var status = ExecutionRunStatus.Completed;

            for (var i = 0; i < toRun.Count; i++)
            {
                var nodeId = toRun[i];

                if (linkedCts.Token.IsCancellationRequested)
                {
                    status = ExecutionRunStatus.Cancelled;
                    RevertRemainingToStale(toRun, i);
                    for (var j = i; j < toRun.Count; j++)
                    {
                        skipped.Add(toRun[j]);
                    }
                    break;
                }

                if (blockedDescendants.Contains(nodeId))
                {
                    skipped.Add(nodeId);
                    SetVisualState(nodeId, NodeExecutionState.Stale, progress: null, message: "Skipped due to upstream error");
                    continue;
                }

                var outcome = await ExecuteSingleNodeAsync(nodeId, effectiveProps, linkedCts.Token)
                    .ConfigureAwait(false);

                if (outcome.Cancelled)
                {
                    status = ExecutionRunStatus.Cancelled;
                    RevertRemainingToStale(toRun, i + 1);
                    for (var j = i + 1; j < toRun.Count; j++)
                    {
                        skipped.Add(toRun[j]);
                    }
                    break;
                }

                if (outcome.Error is not null)
                {
                    failed.Add(nodeId);
                    status = ExecutionRunStatus.Failed;

                    // Downstream descendants of a failed node cannot run reliably
                    var descendants = DirtyPropagator.GetDescendants(Graph, [nodeId], includeRoots: false);
                    foreach (var d in descendants)
                    {
                        blockedDescendants.Add(d);
                    }

                    if (!Options.ContinueOnError)
                    {
                        RevertRemainingToStale(toRun, i + 1);
                        for (var j = i + 1; j < toRun.Count; j++)
                        {
                            skipped.Add(toRun[j]);
                        }
                        break;
                    }
                }
                else
                {
                    executed.Add(nodeId);
                }
            }

            stopwatch.Stop();
            var summary = new ExecutionRunSummary(
                status,
                executed,
                cached,
                failed,
                skipped,
                stopwatch.Elapsed);
            ExecutionCompleted?.Invoke(summary);
            return summary;
        }
        finally
        {
            IsRunning = false;
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeRunCts, linkedCts))
                {
                    _activeRunCts = null;
                }
            }
            _executionGate.Release();
        }
    }

    private readonly record struct SingleNodeOutcome(
        NodeExecutionState FinalState,
        bool Cancelled,
        Exception? Error);

    private async Task<SingleNodeOutcome> ExecuteSingleNodeAsync(
        string nodeId,
        IReadOnlyDictionary<string, object?> properties,
        CancellationToken ct)
    {
        if (!Graph.TryGetNode(nodeId, out var node) || node is null)
        {
            lock (_stateLock)
            {
                _dirtyNodeIds.Remove(nodeId);
            }
            return new SingleNodeOutcome(NodeExecutionState.Idle, Cancelled: false, Error: null);
        }

        var nodeWatch = Stopwatch.StartNew();

        if (!Registry.TryGetExecutor(node.Type, out var executor) || executor is null)
        {
            if (Options.MissingExecutorBehavior == MissingExecutorBehavior.SkipAsCompleted)
            {
                await Cache.SetNodeOutputsAsync(node.Id, NodeExecutionResult.Empty.Outputs)
                    .ConfigureAwait(false);
                lock (_stateLock)
                {
                    _dirtyNodeIds.Remove(node.Id);
                }
                SetVisualState(node.Id, NodeExecutionState.Completed, progress: null);
                nodeWatch.Stop();
                NodeCompleted?.Invoke(new NodeCompletedEventArgs(
                    node.Id,
                    node.Type,
                    nodeWatch.Elapsed,
                    NodeExecutionResult.Empty.Outputs));
                return new SingleNodeOutcome(NodeExecutionState.Completed, Cancelled: false, Error: null);
            }

            var missingEx = new InvalidOperationException(
                $"No INodeExecutor registered for node '{node.Id}' of type '{node.Type}'.");
            await Cache.InvalidateNodeAsync(node.Id, disposeOutputs: false).ConfigureAwait(false);
            SetVisualState(node.Id, NodeExecutionState.Error, progress: null, message: missingEx.Message);
            nodeWatch.Stop();
            NodeFailed?.Invoke(new NodeFailedEventArgs(node.Id, node.Type, nodeWatch.Elapsed, missingEx));
            return new SingleNodeOutcome(NodeExecutionState.Error, Cancelled: false, Error: missingEx);
        }

        long capturedDirtyVersion;
        lock (_stateLock)
        {
            _nodeDirtyVersions.TryGetValue(node.Id, out capturedDirtyVersion);
        }

        SetVisualState(node.Id, NodeExecutionState.Running, progress: null);
        NodeStarted?.Invoke(new NodeExecutionEventArgs(node.Id, node.Type, DateTimeOffset.UtcNow));

        var inputs = DirtyPropagator.ResolveInputs(Graph, node.Id, Cache);
        var context = new NodeExecutionContext(
            node,
            Graph,
            inputs,
            Cache,
            Options.Services,
            properties,
            reportProgress: (progress, message) =>
            {
                if (ct.IsCancellationRequested) return;
                SetVisualState(node.Id, NodeExecutionState.Running, progress, message);
                NodeProgress?.Invoke(new NodeProgressEventArgs(node.Id, progress, message));
            });

        try
        {
            ct.ThrowIfCancellationRequested();
            var result = await executor.ExecuteAsync(context, ct).ConfigureAwait(false)
                ?? NodeExecutionResult.Empty;
            ct.ThrowIfCancellationRequested();

            bool stillCurrent;
            lock (_stateLock)
            {
                _nodeDirtyVersions.TryGetValue(node.Id, out var latestVersion);
                stillCurrent = latestVersion == capturedDirtyVersion;
                if (stillCurrent)
                {
                    _dirtyNodeIds.Remove(node.Id);
                }
            }

            if (!stillCurrent)
            {
                SetVisualState(node.Id, NodeExecutionState.Stale, progress: null);
                return new SingleNodeOutcome(NodeExecutionState.Stale, Cancelled: true, Error: null);
            }

            await Cache.SetNodeOutputsAsync(node.Id, result.Outputs).ConfigureAwait(false);

            SetVisualState(node.Id, NodeExecutionState.Completed, progress: null, message: result.Message);
            nodeWatch.Stop();
            NodeCompleted?.Invoke(new NodeCompletedEventArgs(
                node.Id,
                node.Type,
                nodeWatch.Elapsed,
                result.Outputs,
                result.Message));

            return new SingleNodeOutcome(NodeExecutionState.Completed, Cancelled: false, Error: null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            lock (_stateLock)
            {
                _dirtyNodeIds.Add(node.Id);
            }
            SetVisualState(node.Id, NodeExecutionState.Stale, progress: null);
            return new SingleNodeOutcome(NodeExecutionState.Stale, Cancelled: true, Error: null);
        }
        catch (Exception ex)
        {
            await Cache.InvalidateNodeAsync(node.Id, disposeOutputs: false).ConfigureAwait(false);
            lock (_stateLock)
            {
                _dirtyNodeIds.Add(node.Id);
            }
            SetVisualState(node.Id, NodeExecutionState.Error, progress: null, message: ex.Message);
            nodeWatch.Stop();
            NodeFailed?.Invoke(new NodeFailedEventArgs(node.Id, node.Type, nodeWatch.Elapsed, ex));
            return new SingleNodeOutcome(NodeExecutionState.Error, Cancelled: false, Error: ex);
        }
    }

    private void ScheduleAutoRun()
    {
        if (_isDisposed) return;

        CancellationTokenSource nextCts;
        CancellationTokenSource? previousAutoCts;
        CancellationTokenSource? previousActiveCts;

        lock (_stateLock)
        {
            previousAutoCts = _autoRunCts;
            previousActiveCts = _activeRunCts;
            nextCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
            _autoRunCts = nextCts;
        }

        SafeCancel(previousAutoCts);
        SafeCancel(previousActiveCts);

        var runTask = RunDebouncedAutoAsync(nextCts);
        lock (_stateLock)
        {
            _currentAutoRunTask = runTask;
        }
    }

    private async Task RunDebouncedAutoAsync(CancellationTokenSource cts)
    {
        try
        {
            var debounce = Options.AutoRunDebounce;
            if (debounce > TimeSpan.Zero)
            {
                await Task.Delay(debounce, cts.Token).ConfigureAwait(false);
            }

            if (cts.Token.IsCancellationRequested || _isDisposed || _mode != ExecutionMode.Auto)
            {
                return;
            }

            await ExecuteSubsetAsync(
                scopeNodeIds: null,
                forceRecompute: false,
                properties: null,
                cancellationToken: cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer edit or explicitly cancelled
        }
        finally
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_autoRunCts, cts))
                {
                    _autoRunCts = null;
                }
            }
            cts.Dispose();
        }
    }

    private void CancelPendingAutoRun()
    {
        CancellationTokenSource? autoCts;
        lock (_stateLock)
        {
            autoCts = _autoRunCts;
            _autoRunCts = null;
        }
        SafeCancel(autoCts);
    }

    private void HandleControllerNodeDataChanged(string nodeId)
    {
        if (_isDisposed) return;
        MarkDirty(nodeId);
    }

    private void HandleControllerGraphChanged()
    {
        if (_isDisposed || _suppressGraphChanged) return;

        List<string>? removedNodes = null;
        HashSet<string>? dirtyRoots = null;

        lock (_stateLock)
        {
            var currentNodes = new HashSet<string>(Graph.Nodes.Count, StringComparer.Ordinal);
            foreach (var node in Graph.Nodes)
            {
                currentNodes.Add(node.Id);
                if (!_knownNodeIds.Contains(node.Id))
                {
                    dirtyRoots ??= new HashSet<string>(StringComparer.Ordinal);
                    dirtyRoots.Add(node.Id);
                }
            }

            foreach (var oldNodeId in _knownNodeIds)
            {
                if (!currentNodes.Contains(oldNodeId))
                {
                    removedNodes ??= [];
                    removedNodes.Add(oldNodeId);
                    _dirtyNodeIds.Remove(oldNodeId);
                }
            }

            var currentEdges = new Dictionary<string, EdgeSignature>(Graph.Edges.Count, StringComparer.Ordinal);
            foreach (var edge in Graph.Edges)
            {
                var sig = new EdgeSignature(edge.SourceNodeId, edge.SourcePortId, edge.TargetNodeId, edge.TargetPortId);
                currentEdges[edge.Id] = sig;

                if (!_knownEdges.TryGetValue(edge.Id, out var prevSig) || prevSig != sig)
                {
                    if (currentNodes.Contains(edge.TargetNodeId))
                    {
                        dirtyRoots ??= new HashSet<string>(StringComparer.Ordinal);
                        dirtyRoots.Add(edge.TargetNodeId);
                    }
                    if (_knownEdges.TryGetValue(edge.Id, out prevSig) &&
                        !string.Equals(prevSig.TargetNodeId, edge.TargetNodeId, StringComparison.Ordinal) &&
                        currentNodes.Contains(prevSig.TargetNodeId))
                    {
                        dirtyRoots ??= new HashSet<string>(StringComparer.Ordinal);
                        dirtyRoots.Add(prevSig.TargetNodeId);
                    }
                }
            }

            foreach (var kvp in _knownEdges)
            {
                if (!currentEdges.ContainsKey(kvp.Key) && currentNodes.Contains(kvp.Value.TargetNodeId))
                {
                    dirtyRoots ??= new HashSet<string>(StringComparer.Ordinal);
                    dirtyRoots.Add(kvp.Value.TargetNodeId);
                }
            }

            if (removedNodes is null && dirtyRoots is null)
            {
                return;
            }

            _knownNodeIds.Clear();
            foreach (var id in currentNodes)
            {
                _knownNodeIds.Add(id);
            }

            _knownEdges.Clear();
            foreach (var kvp in currentEdges)
            {
                _knownEdges[kvp.Key] = kvp.Value;
            }
        }

        if (removedNodes is not null)
        {
            foreach (var removedId in removedNodes)
            {
                TrackBackgroundTask(Cache.RemoveNodeAsync(removedId).AsTask());
            }
        }

        if (dirtyRoots is not null && dirtyRoots.Count > 0)
        {
            MarkDirty(dirtyRoots);
        }
    }

    private void SnapshotTopologyLocked()
    {
        _knownNodeIds.Clear();
        foreach (var node in Graph.Nodes)
        {
            _knownNodeIds.Add(node.Id);
        }

        _knownEdges.Clear();
        foreach (var edge in Graph.Edges)
        {
            _knownEdges[edge.Id] = new EdgeSignature(
                edge.SourceNodeId,
                edge.SourcePortId,
                edge.TargetNodeId,
                edge.TargetPortId);
        }
    }

    private bool NeedsExecution(string nodeId)
    {
        lock (_stateLock)
        {
            if (_dirtyNodeIds.Contains(nodeId))
            {
                return true;
            }
        }

        return !Cache.IsNodeValid(nodeId);
    }

    private bool HasPendingDirtyNodes()
    {
        foreach (var node in Graph.Nodes)
        {
            if (NeedsExecution(node.Id))
            {
                return true;
            }
        }
        return false;
    }

    private void RevertRemainingToStale(IReadOnlyList<string> toRun, int startIndex)
    {
        if (!Options.SyncControllerVisualState || startIndex >= toRun.Count)
        {
            return;
        }

        WithSuppressedGraphChanged(() =>
        {
            Controller.RunBatch(() =>
            {
                for (var i = startIndex; i < toRun.Count; i++)
                {
                    Controller.SetNodeExecutionState(toRun[i], NodeExecutionState.Stale, progress: null);
                }
            });
        });
    }

    private void SetVisualState(string nodeId, NodeExecutionState state, double? progress, string? message = null)
    {
        if (!Options.SyncControllerVisualState) return;
        WithSuppressedGraphChanged(() => Controller.SetNodeExecutionState(nodeId, state, progress, message));
    }

    private void WithSuppressedGraphChanged(Action action)
    {
        _suppressGraphChanged = true;
        try
        {
            action();
        }
        finally
        {
            _suppressGraphChanged = false;
        }
    }

    private void TrackBackgroundTask(Task task)
    {
        if (task.IsCompleted) return;
        lock (_stateLock)
        {
            _pendingBackgroundTasks.Add(task);
        }
    }

    private async Task FlushBackgroundTasksAsync()
    {
        Task[] pending;
        lock (_stateLock)
        {
            if (_pendingBackgroundTasks.Count == 0)
            {
                return;
            }
            pending = _pendingBackgroundTasks.ToArray();
            _pendingBackgroundTasks.Clear();
        }

        await Task.WhenAll(pending).ConfigureAwait(false);
    }

    private static void SafeCancel(CancellationTokenSource? cts)
    {
        if (cts is null) return;
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed
        }
    }
}
