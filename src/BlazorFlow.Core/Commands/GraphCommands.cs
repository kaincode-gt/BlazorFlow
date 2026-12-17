using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Core.Commands;

public sealed record NodePositionSnapshot(string Id, double OldX, double OldY, double NewX, double NewY);

public sealed class AddNodeCommand(NodeModel node) : IFlowCommand
{
    public string Description => $"Add node '{node.Id}'";

    public void Execute(FlowGraph graph)
    {
        if (!graph.TryGetNode(node.Id, out _))
        {
            graph.AddNode(node);
        }
    }

    public void Undo(FlowGraph graph)
    {
        graph.RemoveNode(node.Id);
    }
}

public sealed class RemoveNodeCommand : IFlowCommand
{
    private readonly NodeModel _node;
    private readonly List<EdgeModel> _removedEdges;

    public string Description => $"Remove node '{_node.Id}'";

    public RemoveNodeCommand(NodeModel node, IEnumerable<EdgeModel> incidentEdges)
    {
        _node = node;
        _removedEdges = incidentEdges.ToList();
    }

    public void Execute(FlowGraph graph)
    {
        graph.RemoveNode(_node.Id);
    }

    public void Undo(FlowGraph graph)
    {
        if (!graph.TryGetNode(_node.Id, out _))
        {
            graph.AddNode(_node);
        }

        foreach (var edge in _removedEdges)
        {
            if (!graph.TryGetEdge(edge.Id, out _))
            {
                graph.AddEdge(edge);
            }
        }
    }
}

public sealed class AddEdgeCommand(EdgeModel edge) : IFlowCommand
{
    public string Description => $"Connect '{edge.SourceNodeId}' -> '{edge.TargetNodeId}'";

    public void Execute(FlowGraph graph)
    {
        if (!graph.TryGetEdge(edge.Id, out _))
        {
            graph.AddEdge(edge);
        }
    }

    public void Undo(FlowGraph graph)
    {
        graph.RemoveEdge(edge.Id);
    }
}

public sealed class RemoveEdgeCommand(EdgeModel edge) : IFlowCommand
{
    public string Description => $"Remove edge '{edge.Id}'";

    public void Execute(FlowGraph graph)
    {
        graph.RemoveEdge(edge.Id);
    }

    public void Undo(FlowGraph graph)
    {
        if (!graph.TryGetEdge(edge.Id, out _))
        {
            graph.AddEdge(edge);
        }
    }
}

public sealed class MoveNodesCommand(IReadOnlyList<NodePositionSnapshot> moves) : IFlowCommand
{
    public string Description => moves.Count == 1 ? $"Move node '{moves[0].Id}'" : $"Move {moves.Count} nodes";

    public void Execute(FlowGraph graph)
    {
        foreach (var move in moves)
        {
            if (graph.TryGetNode(move.Id, out var node) && node is not null)
            {
                node.X = move.NewX;
                node.Y = move.NewY;
                node.IsDragging = false;
            }
        }
        graph.TouchVersion();
    }

    public void Undo(FlowGraph graph)
    {
        foreach (var move in moves)
        {
            if (graph.TryGetNode(move.Id, out var node) && node is not null)
            {
                node.X = move.OldX;
                node.Y = move.OldY;
                node.IsDragging = false;
            }
        }
        graph.TouchVersion();
    }
}

public sealed class DeleteElementsCommand : IFlowCommand
{
    private readonly List<NodeModel> _nodes;
    private readonly List<EdgeModel> _edges;

    public string Description => $"Delete {_nodes.Count} node(s), {_edges.Count} edge(s)";

    public DeleteElementsCommand(IEnumerable<NodeModel> nodes, IEnumerable<EdgeModel> edges)
    {
        _nodes = nodes.ToList();
        _edges = edges.DistinctBy(e => e.Id).ToList();
    }

    public void Execute(FlowGraph graph)
    {
        foreach (var edge in _edges)
        {
            graph.RemoveEdge(edge.Id);
        }

        foreach (var node in _nodes)
        {
            graph.RemoveNode(node.Id);
        }
    }

    public void Undo(FlowGraph graph)
    {
        foreach (var node in _nodes)
        {
            if (!graph.TryGetNode(node.Id, out _))
            {
                graph.AddNode(node);
            }
        }

        foreach (var edge in _edges)
        {
            if (!graph.TryGetEdge(edge.Id, out _))
            {
                graph.AddEdge(edge);
            }
        }
    }
}

public sealed class UpdateNodeDataCommand<TData> : INodeDataCommand
{
    private readonly string _nodeId;
    private readonly TData _oldData;
    private readonly TData _newData;
    private readonly string[] _affectedNodeIds;

    public string Description { get; }
    public IReadOnlyList<string> AffectedNodeIds => _affectedNodeIds;

    public UpdateNodeDataCommand(string nodeId, TData oldData, TData newData, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        _nodeId = nodeId;
        _oldData = oldData;
        _newData = newData;
        _affectedNodeIds = [nodeId];
        Description = description ?? $"Update data on node '{nodeId}'";
    }

    public void Execute(FlowGraph graph)
    {
        if (graph.TryGetNode(_nodeId, out var node) && node is NodeModel<TData> typed)
        {
            typed.Data = _newData;
            typed.MarkDirty();
        }
    }

    public void Undo(FlowGraph graph)
    {
        if (graph.TryGetNode(_nodeId, out var node) && node is NodeModel<TData> typed)
        {
            typed.Data = _oldData;
            typed.MarkDirty();
        }
    }
}
