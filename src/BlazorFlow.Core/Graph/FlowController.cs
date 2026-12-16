using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;

namespace BlazorFlow.Core.Graph;

/// <summary>
/// Coordinates domain mutations, validation, batch snapshot generation, and client intent dispatch.
/// </summary>
public sealed class FlowController
{
    public FlowGraph Graph { get; }

    public event Action? GraphChanged;
    public event Action<ViewportState>? ViewportChanged;
    public event Action<IReadOnlyList<NodeMovedArgs>>? NodesMoved;

    public FlowController(FlowGraph? graph = null)
    {
        Graph = graph ?? new FlowGraph();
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

    public GraphBatchDto CreateSnapshotBatch(bool includeViewport = true)
    {
        var nodes = Graph.Nodes
            .Select(n => new NodeSnapshotDto(n.Id, n.X, n.Y, n.Width, n.Height, n.IsSelected))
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
                e.IsSelected))
            .ToArray();

        return new GraphBatchDto(
            Graph.Version,
            includeViewport ? ViewportDto.FromState(Graph.Viewport) : null,
            nodes,
            edges);
    }
}
