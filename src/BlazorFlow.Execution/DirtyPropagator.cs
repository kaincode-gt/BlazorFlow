using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Execution;

/// <summary>
/// Graph dependency traversal helpers for downstream dirty propagation and upstream ancestor resolution.
/// </summary>
public static class DirtyPropagator
{
    /// <summary>
    /// Returns all nodes reachable downstream from <paramref name="rootNodeIds"/> along directed edges.
    /// </summary>
    public static HashSet<string> GetDescendants(
        FlowGraph graph,
        IEnumerable<string> rootNodeIds,
        bool includeRoots = true)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(rootNodeIds);

        var outgoing = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (!outgoing.TryGetValue(edge.SourceNodeId, out var targets))
            {
                targets = [];
                outgoing[edge.SourceNodeId] = targets;
            }
            targets.Add(edge.TargetNodeId);
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        var result = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rootId in rootNodeIds)
        {
            if (string.IsNullOrEmpty(rootId) || !graph.TryGetNode(rootId, out _))
            {
                continue;
            }

            if (visited.Add(rootId))
            {
                queue.Enqueue(rootId);
                if (includeRoots)
                {
                    result.Add(rootId);
                }
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!outgoing.TryGetValue(current, out var neighbors))
            {
                continue;
            }

            foreach (var next in neighbors)
            {
                if (graph.TryGetNode(next, out _) && visited.Add(next))
                {
                    result.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Returns all upstream nodes that feed into <paramref name="targetNodeIds"/> (reversed edge traversal).
    /// </summary>
    public static HashSet<string> GetAncestors(
        FlowGraph graph,
        IEnumerable<string> targetNodeIds,
        bool includeTargets = true)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(targetNodeIds);

        var incoming = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (!incoming.TryGetValue(edge.TargetNodeId, out var sources))
            {
                sources = [];
                incoming[edge.TargetNodeId] = sources;
            }
            sources.Add(edge.SourceNodeId);
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        var result = new HashSet<string>(StringComparer.Ordinal);

        foreach (var targetId in targetNodeIds)
        {
            if (string.IsNullOrEmpty(targetId) || !graph.TryGetNode(targetId, out _))
            {
                continue;
            }

            if (visited.Add(targetId))
            {
                queue.Enqueue(targetId);
                if (includeTargets)
                {
                    result.Add(targetId);
                }
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!incoming.TryGetValue(current, out var parents))
            {
                continue;
            }

            foreach (var parent in parents)
            {
                if (graph.TryGetNode(parent, out _) && visited.Add(parent))
                {
                    result.Add(parent);
                    queue.Enqueue(parent);
                }
            }
        }

        return result;
    }

    internal static NodeExecutionInputs ResolveInputs(FlowGraph graph, string nodeId, ExecutionCache cache)
    {
        Dictionary<string, List<object?>>? grouped = null;

        foreach (var edge in graph.Edges)
        {
            if (!string.Equals(edge.TargetNodeId, nodeId, StringComparison.Ordinal))
            {
                continue;
            }

            if (cache.TryGetOutput(edge.SourceNodeId, edge.SourcePortId, out var value))
            {
                grouped ??= new Dictionary<string, List<object?>>(StringComparer.Ordinal);
                if (!grouped.TryGetValue(edge.TargetPortId, out var list))
                {
                    list = [];
                    grouped[edge.TargetPortId] = list;
                }
                list.Add(value);
            }
        }

        if (grouped is null || grouped.Count == 0)
        {
            return NodeExecutionInputs.Empty;
        }

        var readonlyMap = new Dictionary<string, IReadOnlyList<object?>>(grouped.Count, StringComparer.Ordinal);
        foreach (var kvp in grouped)
        {
            readonlyMap[kvp.Key] = kvp.Value;
        }

        return new NodeExecutionInputs(readonlyMap);
    }
}
