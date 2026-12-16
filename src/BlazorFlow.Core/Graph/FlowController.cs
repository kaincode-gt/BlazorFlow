using BlazorFlow.Core.Algorithms;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;

namespace BlazorFlow.Core.Graph;

/// <summary>
/// Coordinates domain mutations, validation, batch snapshot generation, and client intent dispatch.
/// </summary>
public sealed class FlowController
{
    public FlowGraph Graph { get; }
    public ConnectionValidator Validator { get; }
    public EdgeType DefaultEdgeType { get; set; } = EdgeType.Bezier;
    public bool DefaultEdgeAnimated { get; set; }

    public event Action? GraphChanged;
    public event Action<ViewportState>? ViewportChanged;
    public event Action<IReadOnlyList<NodeMovedArgs>>? NodesMoved;
    public event Action<IReadOnlyList<NodeResizedArgs>>? NodesResized;
    public event Action<IReadOnlyList<string>>? SelectionChanged;
    public event Action<SelectionChangedArgs>? ElementsSelectionChanged;
    public event Action<EdgeModel>? EdgeConnected;
    public event Action<ConnectionRejectedArgs>? ConnectionRejected;
    public event Action<DeleteSelectionArgs>? ElementsDeleted;

    public FlowController(FlowGraph? graph = null, ConnectionValidator? validator = null)
    {
        Graph = graph ?? new FlowGraph();
        Validator = validator ?? new ConnectionValidator();
    }

    public NodeModel AddNode(NodeModel node)
    {
        var added = Graph.AddNode(node);
        GraphChanged?.Invoke();
        return added;
    }

    public bool RemoveNode(string nodeId)
    {
        var removed = Graph.RemoveNode(nodeId);
        if (removed)
        {
            GraphChanged?.Invoke();
        }
        return removed;
    }

    public EdgeModel AddEdge(EdgeModel edge)
    {
        var added = Graph.AddEdge(edge);
        GraphChanged?.Invoke();
        return added;
    }

    public bool RemoveEdge(string edgeId)
    {
        var removed = Graph.RemoveEdge(edgeId);
        if (removed)
        {
            GraphChanged?.Invoke();
        }
        return removed;
    }

    public bool TryConnect(ConnectionArgs args, out EdgeModel? createdEdge, out string? error)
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

        Graph.AddEdge(createdEdge);
        error = null;
        EdgeConnected?.Invoke(createdEdge);
        GraphChanged?.Invoke();
        return true;
    }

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
            GraphChanged?.Invoke();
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
            GraphChanged?.Invoke();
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

    public DeleteSelectionArgs DeleteSelection()
    {
        var nodeIds = Graph.Nodes.Where(n => n.IsSelected).Select(n => n.Id).ToArray();
        var edgeIds = Graph.Edges.Where(e => e.IsSelected).Select(e => e.Id).ToArray();
        return DeleteElementsCore(nodeIds, edgeIds);
    }

    public DeleteSelectionArgs ApplyClientDeleteSelection(DeleteSelectionArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return DeleteElementsCore(args.NodeIds, args.EdgeIds);
    }

    public void ApplyClientNodesMoved(IReadOnlyList<NodeMovedArgs> updates)
    {
        ArgumentNullException.ThrowIfNull(updates);

        var applied = new List<NodeMovedArgs>(updates.Count);
        foreach (var update in updates)
        {
            if (Graph.TryGetNode(update.Id, out var node) && node is not null)
            {
                node.X = update.NewX;
                node.Y = update.NewY;
                node.IsDragging = false;
                applied.Add(update);
            }
        }

        if (applied.Count > 0)
        {
            NodesMoved?.Invoke(applied);
            GraphChanged?.Invoke();
        }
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
                    p.MaxConnections)).ToArray()))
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
        IReadOnlyList<string> edgeIds)
    {
        var deletedEdges = new List<string>();
        var deletedNodes = new List<string>();

        foreach (var edgeId in edgeIds)
        {
            if (Graph.RemoveEdge(edgeId))
            {
                deletedEdges.Add(edgeId);
            }
        }

        foreach (var nodeId in nodeIds)
        {
            if (Graph.RemoveNode(nodeId))
            {
                deletedNodes.Add(nodeId);
            }
        }

        var result = new DeleteSelectionArgs(deletedNodes, deletedEdges);

        if (deletedNodes.Count > 0 || deletedEdges.Count > 0)
        {
            ElementsDeleted?.Invoke(result);
            SelectionChanged?.Invoke(Graph.Nodes.Where(n => n.IsSelected).Select(n => n.Id).ToArray());
            ElementsSelectionChanged?.Invoke(new SelectionChangedArgs(
                Graph.Nodes.Where(n => n.IsSelected).Select(n => n.Id).ToArray(),
                Graph.Edges.Where(e => e.IsSelected).Select(e => e.Id).ToArray()));
            GraphChanged?.Invoke();
        }

        return result;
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
            GraphChanged?.Invoke();
        }
    }
}
