using BlazorFlow.Core.Models;

namespace BlazorFlow.Core.Graph;

/// <summary>
/// Authoritative in-memory topology and viewport state of a BlazorFlow graph (Cold Path).
/// </summary>
public sealed class FlowGraph
{
    private readonly List<NodeModel> _nodes = [];
    private readonly Dictionary<string, NodeModel> _nodesById = new(StringComparer.Ordinal);
    private readonly List<EdgeModel> _edges = [];
    private readonly Dictionary<string, EdgeModel> _edgesById = new(StringComparer.Ordinal);

    public IReadOnlyList<NodeModel> Nodes => _nodes;
    public IReadOnlyList<EdgeModel> Edges => _edges;
    public ViewportState Viewport { get; private set; } = ViewportState.Default;
    public long Version { get; private set; }

    public NodeModel AddNode(NodeModel node)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (!_nodesById.TryAdd(node.Id, node))
        {
            throw new InvalidOperationException($"A node with id '{node.Id}' already exists in the graph.");
        }

        foreach (var port in node.Ports)
        {
            port.NodeId = node.Id;
        }

        _nodes.Add(node);
        Version++;
        return node;
    }

    public bool RemoveNode(string nodeId)
    {
        if (!_nodesById.Remove(nodeId, out var node))
        {
            return false;
        }

        _nodes.Remove(node);

        for (var i = _edges.Count - 1; i >= 0; i--)
        {
            var edge = _edges[i];
            if (string.Equals(edge.SourceNodeId, nodeId, StringComparison.Ordinal) ||
                string.Equals(edge.TargetNodeId, nodeId, StringComparison.Ordinal))
            {
                _edgesById.Remove(edge.Id);
                _edges.RemoveAt(i);
            }
        }

        Version++;
        return true;
    }

    public bool TryGetNode(string nodeId, out NodeModel? node)
        => _nodesById.TryGetValue(nodeId, out node);

    public EdgeModel AddEdge(EdgeModel edge)
    {
        ArgumentNullException.ThrowIfNull(edge);

        if (!_edgesById.TryAdd(edge.Id, edge))
        {
            throw new InvalidOperationException($"An edge with id '{edge.Id}' already exists in the graph.");
        }

        _edges.Add(edge);
        Version++;
        return edge;
    }

    public bool RemoveEdge(string edgeId)
    {
        if (!_edgesById.Remove(edgeId, out var edge))
        {
            return false;
        }

        _edges.Remove(edge);
        Version++;
        return true;
    }

    public bool TryGetEdge(string edgeId, out EdgeModel? edge)
        => _edgesById.TryGetValue(edgeId, out edge);

    public bool SetViewport(ViewportState viewport)
    {
        ArgumentNullException.ThrowIfNull(viewport);

        if (Viewport == viewport)
        {
            return false;
        }

        Viewport = viewport;
        Version++;
        return true;
    }

    public void TouchVersion()
    {
        Version++;
    }

    public void Clear()
    {
        if (_nodes.Count == 0 && _edges.Count == 0)
        {
            return;
        }

        _nodes.Clear();
        _nodesById.Clear();
        _edges.Clear();
        _edgesById.Clear();
        Version++;
    }
}
