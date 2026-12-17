using BlazorFlow.Core.Algorithms;
using BlazorFlow.Core.Commands;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;

namespace BlazorFlow.Core.Graph;

/// <summary>
/// Coordinates domain mutations, validation, Undo/Redo command history, batch snapshot generation, and client intent dispatch.
/// </summary>
public sealed class FlowController
{
    private int _batchDepth;
    private bool _batchGraphChanged;
    private bool _batchHistoryChanged;
    private readonly List<NodeDataChangedArgs> _batchNodeDataChanges = [];
    private readonly Dictionary<string, int> _batchNodeDataIndex = new(StringComparer.Ordinal);

    public FlowGraph Graph { get; }
    public ConnectionValidator Validator { get; }
    public CommandHistory History { get; }
    public EdgeType DefaultEdgeType { get; set; } = EdgeType.Bezier;
    public bool DefaultEdgeAnimated { get; set; }

    public bool CanUndo => History.CanUndo;
    public bool CanRedo => History.CanRedo;

    public event Action? GraphChanged;
    public event Action? HistoryChanged;
    public event Action<ViewportState>? ViewportChanged;
    public event Action<IReadOnlyList<NodeMovedArgs>>? NodesMoved;
    public event Action<IReadOnlyList<NodeResizedArgs>>? NodesResized;
    public event Action<IReadOnlyList<string>>? SelectionChanged;
    public event Action<SelectionChangedArgs>? ElementsSelectionChanged;
    public event Action<EdgeModel>? EdgeConnected;
    public event Action<ConnectionRejectedArgs>? ConnectionRejected;
    public event Action<DeleteSelectionArgs>? ElementsDeleted;
    public event Action<string>? NodeDataChanged;
    public event Action<NodeDataChangedArgs>? NodeDataUpdated;
    public event Action<NodeExecutionStateChangedArgs>? NodeExecutionStateChanged;

    public FlowController(
        FlowGraph? graph = null,
        ConnectionValidator? validator = null,
        CommandHistory? history = null)
    {
        Graph = graph ?? new FlowGraph();
        Validator = validator ?? new ConnectionValidator();
        History = history ?? new CommandHistory();
        History.Changed += NotifyHistoryChanged;
    }

    /// <summary>
    /// Groups multiple mutations into a single deferred <see cref="GraphChanged"/> and <see cref="HistoryChanged"/> notification.
    /// Useful when loading or mutating hundreds/thousands of nodes and edges at once.
    /// </summary>
    public void RunBatch(Action batchAction)
    {
        ArgumentNullException.ThrowIfNull(batchAction);
        _batchDepth++;
        try
        {
            batchAction();
        }
        finally
        {
            _batchDepth--;
            if (_batchDepth == 0)
            {
                var fireHistory = _batchHistoryChanged;
                var fireGraph = _batchGraphChanged;
                var pendingDataChanges = _batchNodeDataChanges.Count > 0
                    ? _batchNodeDataChanges.ToArray()
                    : null;

                _batchHistoryChanged = false;
                _batchGraphChanged = false;
                _batchNodeDataChanges.Clear();
                _batchNodeDataIndex.Clear();

                if (fireHistory)
                {
                    HistoryChanged?.Invoke();
                }

                if (pendingDataChanges is not null)
                {
                    foreach (var change in pendingDataChanges)
                    {
                        NodeDataChanged?.Invoke(change.NodeId);
                        NodeDataUpdated?.Invoke(change);
                    }
                }

                if (fireGraph)
                {
                    GraphChanged?.Invoke();
                }
            }
        }
    }

    public NodeModel AddNode(NodeModel node, bool recordHistory = true)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (recordHistory)
        {
            History.Execute(new AddNodeCommand(node), Graph);
        }
        else
        {
            Graph.AddNode(node);
        }

        NotifyGraphChanged();
        return node;
    }

    public bool RemoveNode(string nodeId, bool recordHistory = true)
    {
        if (!Graph.TryGetNode(nodeId, out var node) || node is null)
        {
            return false;
        }

        if (recordHistory)
        {
            var incidentEdges = Graph.Edges
                .Where(e => string.Equals(e.SourceNodeId, nodeId, StringComparison.Ordinal) ||
                            string.Equals(e.TargetNodeId, nodeId, StringComparison.Ordinal))
                .ToArray();
            History.Execute(new RemoveNodeCommand(node, incidentEdges), Graph);
        }
        else
        {
            Graph.RemoveNode(nodeId);
        }

        NotifyGraphChanged();
        return true;
    }

    public EdgeModel AddEdge(EdgeModel edge, bool recordHistory = true)
    {
        ArgumentNullException.ThrowIfNull(edge);

        if (recordHistory)
        {
            History.Execute(new AddEdgeCommand(edge), Graph);
        }
        else
        {
            Graph.AddEdge(edge);
        }

        NotifyGraphChanged();
        return edge;
    }

    public bool RemoveEdge(string edgeId, bool recordHistory = true)
    {
        if (!Graph.TryGetEdge(edgeId, out var edge) || edge is null)
        {
            return false;
        }

        if (recordHistory)
        {
            History.Execute(new RemoveEdgeCommand(edge), Graph);
        }
        else
        {
            Graph.RemoveEdge(edgeId);
        }

        NotifyGraphChanged();
        return true;
    }

    public bool TryConnect(ConnectionArgs args, out EdgeModel? createdEdge, out string? error, bool recordHistory = true)
    {
        var result = Validator.Validate(Graph, args);
        if (!result.IsValid)
        {
            createdEdge = null;
            error = result.Reason ?? "Invalid connection.";
            ConnectionRejected?.Invoke(new ConnectionRejectedArgs(args, error));
            return false;
        }

        createdEdge = new EdgeModel
        {
            SourceNodeId = args.SourceNodeId,
            SourcePortId = args.SourcePortId,
            TargetNodeId = args.TargetNodeId,
            TargetPortId = args.TargetPortId,
            Type = DefaultEdgeType,
            Animated = DefaultEdgeAnimated
        };

        if (recordHistory)
        {
            History.Execute(new AddEdgeCommand(createdEdge), Graph);
        }
        else
        {
            Graph.AddEdge(createdEdge);
        }

        error = null;
        EdgeConnected?.Invoke(createdEdge);
        NotifyGraphChanged();
        return true;
    }

    public bool Undo()
    {
        if (!History.TryUndo(Graph, out var undoneCommand))
        {
            return false;
        }

        if (undoneCommand is INodeDataCommand dataCommand)
        {
            foreach (var nodeId in dataCommand.AffectedNodeIds)
            {
                if (Graph.TryGetNode(nodeId, out var node) && node is not null)
                {
                    EmitNodeDataChanged(nodeId, null, node.RenderVersion);
                }
            }
        }

        NotifySelectionState();
        NotifyGraphChanged();
        return true;
    }

    public bool Redo()
    {
        if (!History.TryRedo(Graph, out var redoneCommand))
        {
            return false;
        }

        if (redoneCommand is INodeDataCommand dataCommand)
        {
            foreach (var nodeId in dataCommand.AffectedNodeIds)
            {
                if (Graph.TryGetNode(nodeId, out var node) && node is not null)
                {
                    EmitNodeDataChanged(nodeId, null, node.RenderVersion);
                }
            }
        }

        NotifySelectionState();
        NotifyGraphChanged();
        return true;
    }

    /// <summary>
    /// Marks a node dirty and raises <see cref="NodeDataChanged"/> (and <see cref="NodeDataUpdated"/>)
    /// for changes made inside the node UI or from an external inspector panel.
    /// </summary>
    public bool NotifyNodeDataChanged(string nodeId, string? propertyName = null, bool notifyGraphChanged = false)
    {
        if (string.IsNullOrEmpty(nodeId) || !Graph.TryGetNode(nodeId, out var node) || node is null)
        {
            return false;
        }

        node.MarkDirty();
        EmitNodeDataChanged(nodeId, propertyName, node.RenderVersion);

        if (notifyGraphChanged)
        {
            Graph.TouchVersion();
            NotifyGraphChanged();
        }

        return true;
    }

    /// <summary>
    /// Replaces the strongly-typed payload on a <see cref="NodeModel{TData}"/> with optional Undo/Redo support,
    /// marking the node dirty and raising <see cref="NodeDataChanged"/>.
    /// </summary>
    public bool UpdateNodeData<TData>(
        string nodeId,
        TData newData,
        bool recordHistory = true,
        string? propertyName = null,
        string? description = null)
    {
        if (string.IsNullOrEmpty(nodeId) ||
            !Graph.TryGetNode(nodeId, out var node) ||
            node is not NodeModel<TData> typed)
        {
            return false;
        }

        if (EqualityComparer<TData>.Default.Equals(typed.Data, newData))
        {
            return false;
        }

        var command = new UpdateNodeDataCommand<TData>(nodeId, typed.Data, newData, description);
        if (recordHistory)
        {
            History.Execute(command, Graph);
        }
        else
        {
            command.Execute(Graph);
        }

        EmitNodeDataChanged(nodeId, propertyName, typed.RenderVersion);
        return true;
    }

    /// <summary>
    /// Executes a custom <see cref="IFlowCommand"/> (such as a coalescing property edit command)
    /// against this controller's graph, optionally recording it in <see cref="History"/> and notifying
    /// <see cref="NodeDataChanged"/> when the command implements <see cref="INodeDataCommand"/>.
    /// </summary>
    public void ExecuteCommand(
        IFlowCommand command,
        bool recordHistory = true,
        string? propertyName = null,
        bool notifyGraphChanged = false)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (recordHistory)
        {
            History.Execute(command, Graph);
        }
        else
        {
            command.Execute(Graph);
        }

        if (command is INodeDataCommand dataCommand)
        {
            foreach (var nodeId in dataCommand.AffectedNodeIds)
            {
                if (Graph.TryGetNode(nodeId, out var node) && node is not null)
                {
                    EmitNodeDataChanged(nodeId, propertyName, node.RenderVersion);
                }
            }
        }

        if (notifyGraphChanged)
        {
            Graph.TouchVersion();
            NotifyGraphChanged();
        }
    }

    /// <summary>
    /// Updates the domain-agnostic visual execution state and optional progress [0.0..1.0] of a node
    /// without recording an Undo/Redo command.
    /// </summary>
    public bool SetNodeExecutionState(
        string nodeId,
        NodeExecutionState state,
        double? progress = null,
        string? message = null)
    {
        if (string.IsNullOrEmpty(nodeId) || !Graph.TryGetNode(nodeId, out var node) || node is null)
        {
            return false;
        }

        double? normalizedProgress = progress.HasValue && double.IsFinite(progress.Value)
            ? Math.Clamp(progress.Value, 0.0, 1.0)
            : null;

        if (node.ExecutionState == state &&
            node.ExecutionProgress == normalizedProgress &&
            string.Equals(node.ExecutionMessage, message, StringComparison.Ordinal))
        {
            return false;
        }

        var previousState = node.ExecutionState;
        node.ExecutionState = state;
        node.ExecutionProgress = normalizedProgress;
        node.ExecutionMessage = message;
        node.MarkDirty();
        Graph.TouchVersion();

        NodeExecutionStateChanged?.Invoke(
            new NodeExecutionStateChangedArgs(nodeId, previousState, state, normalizedProgress, message));
        NotifyGraphChanged();
        return true;
    }

    /// <summary>
    /// Resets every node's execution state, progress, and message back to <see cref="NodeExecutionState.Idle"/>.
    /// </summary>
    public void ResetExecutionStates()
    {
        RunBatch(() =>
        {
            foreach (var node in Graph.Nodes)
            {
                SetNodeExecutionState(node.Id, NodeExecutionState.Idle, progress: null, message: null);
            }
        });
    }

    public void ClearGraph(bool clearHistory = true)
    {
        Graph.Clear();
        if (clearHistory)
        {
            History.Clear();
        }
        NotifySelectionState();
        NotifyGraphChanged();
    }

    /// <summary>
    /// Serializes the current graph to JSON using the provided <paramref name="serializer"/> (or a default instance).
    /// </summary>
    public string ExportJson(FlowGraphSerializer? serializer = null)
        => (serializer ?? new FlowGraphSerializer()).Serialize(Graph);

    /// <summary>
    /// Atomically imports a JSON graph into this controller using the provided <paramref name="serializer"/>.
    /// </summary>
    public FlowGraphDocument ImportJson(string json, FlowGraphSerializer? serializer = null, bool clearHistory = true)
        => (serializer ?? new FlowGraphSerializer()).LoadInto(this, json, clearHistory);

    public void SetEdgeTypeForAll(EdgeType edgeType)
    {
        DefaultEdgeType = edgeType;
        var changed = false;
        foreach (var edge in Graph.Edges)
        {
            if (edge.Type != edgeType)
            {
                edge.Type = edgeType;
                changed = true;
            }
        }

        if (changed)
        {
            Graph.TouchVersion();
            NotifyGraphChanged();
        }
    }

    public void SetViewport(ViewportState viewport, bool fromClient = false)
    {
        if (!Graph.SetViewport(viewport))
        {
            return;
        }

        ViewportChanged?.Invoke(viewport);

        if (!fromClient)
        {
            NotifyGraphChanged();
        }
    }

    public void SelectNodes(IEnumerable<string> nodeIds)
    {
        ArgumentNullException.ThrowIfNull(nodeIds);
        ApplySelectionCore(nodeIds, [], fromClient: false);
    }

    public void SelectElements(IEnumerable<string> nodeIds, IEnumerable<string> edgeIds)
    {
        ArgumentNullException.ThrowIfNull(nodeIds);
        ArgumentNullException.ThrowIfNull(edgeIds);
        ApplySelectionCore(nodeIds, edgeIds, fromClient: false);
    }

    public void ClearSelection()
    {
        ApplySelectionCore([], [], fromClient: false);
    }

    public void ApplyClientSelectionChanged(IReadOnlyList<string> selectedNodeIds)
    {
        ArgumentNullException.ThrowIfNull(selectedNodeIds);
        ApplySelectionCore(selectedNodeIds, [], fromClient: true);
    }

    public void ApplyClientSelectionChanged(SelectionChangedArgs selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ApplySelectionCore(selection.NodeIds, selection.EdgeIds, fromClient: true);
    }

    public void ApplyClientEdgeConnected(ConnectionArgs args)
    {
        TryConnect(args, out _, out _);
    }

    public DeleteSelectionArgs DeleteSelection(bool recordHistory = true)
    {
        var nodeIds = Graph.Nodes.Where(n => n.IsSelected).Select(n => n.Id).ToArray();
        var edgeIds = Graph.Edges.Where(e => e.IsSelected).Select(e => e.Id).ToArray();
        return DeleteElementsCore(nodeIds, edgeIds, recordHistory);
    }

    public DeleteSelectionArgs ApplyClientDeleteSelection(DeleteSelectionArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return DeleteElementsCore(args.NodeIds, args.EdgeIds, recordHistory: true);
    }

    public void ApplyClientNodesMoved(IReadOnlyList<NodeMovedArgs> updates, bool recordHistory = true)
    {
        ArgumentNullException.ThrowIfNull(updates);

        var applied = new List<NodeMovedArgs>(updates.Count);
        var snapshots = new List<NodePositionSnapshot>(updates.Count);

        foreach (var update in updates)
        {
            if (Graph.TryGetNode(update.Id, out var node) && node is not null)
            {
                snapshots.Add(new NodePositionSnapshot(node.Id, node.X, node.Y, update.NewX, update.NewY));
                applied.Add(update);
            }
        }

        if (snapshots.Count == 0)
        {
            return;
        }

        var command = new MoveNodesCommand(snapshots);
        if (recordHistory)
        {
            History.Execute(command, Graph);
        }
        else
        {
            command.Execute(Graph);
        }

        NodesMoved?.Invoke(applied);
        NotifyGraphChanged();
    }

    public void ApplyClientNodesResized(IReadOnlyList<NodeResizedArgs> updates)
    {
        ArgumentNullException.ThrowIfNull(updates);

        var applied = new List<NodeResizedArgs>(updates.Count);
        foreach (var update in updates)
        {
            if (Graph.TryGetNode(update.Id, out var node) && node is not null)
            {
                if (Math.Abs(node.Width - update.Width) > 0.5 ||
                    Math.Abs(node.Height - update.Height) > 0.5)
                {
                    node.Width = update.Width;
                    node.Height = update.Height;
                    applied.Add(update);
                }
            }
        }

        if (applied.Count > 0)
        {
            NodesResized?.Invoke(applied);
        }
    }

    public GraphBatchDto CreateSnapshotBatch(bool includeViewport = true)
    {
        var nodes = Graph.Nodes
            .Select(n => new NodeSnapshotDto(
                n.Id,
                n.X,
                n.Y,
                n.Width,
                n.Height,
                n.IsSelected,
                n.Ports.Select(p => new PortSnapshotDto(
                    p.Id,
                    p.NodeId,
                    p.Type.ToString(),
                    p.Alignment.ToString(),
                    p.DataType,
                    p.MaxConnections)).ToArray(),
                n.ExecutionState.ToString(),
                n.ExecutionProgress))
            .ToArray();

        var edges = Graph.Edges
            .Select(e => new EdgeSnapshotDto(
                e.Id,
                e.SourceNodeId,
                e.SourcePortId,
                e.TargetNodeId,
                e.TargetPortId,
                e.Type.ToString(),
                e.Animated,
                e.IsSelected,
                e.Label))
            .ToArray();

        return new GraphBatchDto(
            Graph.Version,
            includeViewport ? ViewportDto.FromState(Graph.Viewport) : null,
            nodes,
            edges);
    }

    private DeleteSelectionArgs DeleteElementsCore(
        IReadOnlyList<string> nodeIds,
        IReadOnlyList<string> edgeIds,
        bool recordHistory)
    {
        var nodesToRemove = new List<NodeModel>();
        var nodeIdSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in nodeIds)
        {
            if (Graph.TryGetNode(id, out var node) && node is not null && nodeIdSet.Add(id))
            {
                nodesToRemove.Add(node);
            }
        }

        var edgesToRemove = new List<EdgeModel>();
        var edgeIdSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in edgeIds)
        {
            if (Graph.TryGetEdge(id, out var edge) && edge is not null && edgeIdSet.Add(id))
            {
                edgesToRemove.Add(edge);
            }
        }

        // Capture incident edges of deleted nodes so Undo restores them completely
        foreach (var edge in Graph.Edges)
        {
            if ((nodeIdSet.Contains(edge.SourceNodeId) || nodeIdSet.Contains(edge.TargetNodeId)) &&
                edgeIdSet.Add(edge.Id))
            {
                edgesToRemove.Add(edge);
            }
        }

        if (nodesToRemove.Count == 0 && edgesToRemove.Count == 0)
        {
            return new DeleteSelectionArgs([], []);
        }

        var command = new DeleteElementsCommand(nodesToRemove, edgesToRemove);
        if (recordHistory)
        {
            History.Execute(command, Graph);
        }
        else
        {
            command.Execute(Graph);
        }

        var result = new DeleteSelectionArgs(
            nodesToRemove.Select(n => n.Id).ToArray(),
            edgesToRemove.Select(e => e.Id).ToArray());

        ElementsDeleted?.Invoke(result);
        NotifySelectionState();
        NotifyGraphChanged();
        return result;
    }

    private void NotifySelectionState()
    {
        var selectedNodes = Graph.Nodes.Where(n => n.IsSelected).Select(n => n.Id).ToArray();
        var selectedEdges = Graph.Edges.Where(e => e.IsSelected).Select(e => e.Id).ToArray();
        SelectionChanged?.Invoke(selectedNodes);
        ElementsSelectionChanged?.Invoke(new SelectionChangedArgs(selectedNodes, selectedEdges));
    }

    private void ApplySelectionCore(
        IEnumerable<string> nodeIds,
        IEnumerable<string> edgeIds,
        bool fromClient)
    {
        var selectedNodeSet = new HashSet<string>(nodeIds, StringComparer.Ordinal);
        var selectedEdgeSet = new HashSet<string>(edgeIds, StringComparer.Ordinal);
        var changed = false;

        var currentNodes = new List<string>();
        foreach (var node in Graph.Nodes)
        {
            var shouldBeSelected = selectedNodeSet.Contains(node.Id);
            if (node.IsSelected != shouldBeSelected)
            {
                node.IsSelected = shouldBeSelected;
                changed = true;
            }

            if (node.IsSelected)
            {
                currentNodes.Add(node.Id);
            }
        }

        var currentEdges = new List<string>();
        foreach (var edge in Graph.Edges)
        {
            var shouldBeSelected = selectedEdgeSet.Contains(edge.Id);
            if (edge.IsSelected != shouldBeSelected)
            {
                edge.IsSelected = shouldBeSelected;
                changed = true;
            }

            if (edge.IsSelected)
            {
                currentEdges.Add(edge.Id);
            }
        }

        if (!changed)
        {
            return;
        }

        SelectionChanged?.Invoke(currentNodes);
        ElementsSelectionChanged?.Invoke(new SelectionChangedArgs(currentNodes, currentEdges));

        if (!fromClient)
        {
            NotifyGraphChanged();
        }
    }

    private void EmitNodeDataChanged(string nodeId, string? propertyName, long renderVersion)
    {
        var args = new NodeDataChangedArgs(nodeId, propertyName, renderVersion);
        if (_batchDepth > 0)
        {
            if (_batchNodeDataIndex.TryGetValue(nodeId, out var idx))
            {
                _batchNodeDataChanges[idx] = args;
            }
            else
            {
                _batchNodeDataIndex[nodeId] = _batchNodeDataChanges.Count;
                _batchNodeDataChanges.Add(args);
            }
            return;
        }

        NodeDataChanged?.Invoke(nodeId);
        NodeDataUpdated?.Invoke(args);
    }

    private void NotifyGraphChanged()
    {
        if (_batchDepth > 0)
        {
            _batchGraphChanged = true;
            return;
        }

        GraphChanged?.Invoke();
    }

    private void NotifyHistoryChanged()
    {
        if (_batchDepth > 0)
        {
            _batchHistoryChanged = true;
            return;
        }

        HistoryChanged?.Invoke();
    }
}
