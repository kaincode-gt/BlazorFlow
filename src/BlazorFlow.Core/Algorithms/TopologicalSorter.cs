using BlazorFlow.Core.Graph;

namespace BlazorFlow.Core.Algorithms;

public sealed record TopologicalSortResult(
    bool IsAcyclic,
    IReadOnlyList<string> OrderedNodeIds,
    IReadOnlyList<string> CycleNodeIds);

/// <summary>
/// Provides cycle detection and Kahn topological sorting for directed graphs (DAGs).
/// </summary>
public static class TopologicalSorter
{
    public static TopologicalSortResult Sort(FlowGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        var inDegree = new Dictionary<string, int>(graph.Nodes.Count, StringComparer.Ordinal);
        var adjacency = new Dictionary<string, List<string>>(graph.Nodes.Count, StringComparer.Ordinal);

        foreach (var node in graph.Nodes)
        {
            inDegree[node.Id] = 0;
            adjacency[node.Id] = [];
        }

        foreach (var edge in graph.Edges)
        {
            if (!adjacency.TryGetValue(edge.SourceNodeId, out var targets) ||
                !inDegree.ContainsKey(edge.TargetNodeId))
            {
                continue;
            }

            targets.Add(edge.TargetNodeId);
            inDegree[edge.TargetNodeId]++;
        }

        var queue = new Queue<string>();
        foreach (var node in graph.Nodes)
        {
            if (inDegree[node.Id] == 0)
            {
                queue.Enqueue(node.Id);
            }
        }

        var ordered = new List<string>(graph.Nodes.Count);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            ordered.Add(current);

            foreach (var neighbor in adjacency[current])
            {
                var nextDegree = --inDegree[neighbor];
                if (nextDegree == 0)
                {
                    queue.Enqueue(neighbor);
                }
            }
        }

        if (ordered.Count == graph.Nodes.Count)
        {
            return new TopologicalSortResult(true, ordered, []);
        }

        var orderedSet = new HashSet<string>(ordered, StringComparer.Ordinal);
        var cycleNodes = graph.Nodes
            .Where(n => !orderedSet.Contains(n.Id))
            .Select(n => n.Id)
            .ToArray();

        return new TopologicalSortResult(false, ordered, cycleNodes);
    }

    public static bool HasCycle(FlowGraph graph) => !Sort(graph).IsAcyclic;

    /// <summary>
    /// Returns true if adding a directed edge from <paramref name="sourceNodeId"/> to <paramref name="targetNodeId"/>
    /// would introduce a cycle in the graph.
    /// </summary>
    public static bool WouldCreateCycle(FlowGraph graph, string sourceNodeId, string targetNodeId)
    {
        ArgumentNullException.ThrowIfNull(graph);

        if (string.Equals(sourceNodeId, targetNodeId, StringComparison.Ordinal))
        {
            return true;
        }

        // Adding source -> target creates a cycle iff source is already reachable from target.
        var adjacency = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (!adjacency.TryGetValue(edge.SourceNodeId, out var list))
            {
                list = [];
                adjacency[edge.SourceNodeId] = list;
            }
            list.Add(edge.TargetNodeId);
        }

        var visited = new HashSet<string>(StringComparer.Ordinal) { targetNodeId };
        var queue = new Queue<string>();
        queue.Enqueue(targetNodeId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!adjacency.TryGetValue(current, out var neighbors))
            {
                continue;
            }

            foreach (var next in neighbors)
            {
                if (string.Equals(next, sourceNodeId, StringComparison.Ordinal))
                {
                    return true;
                }

                if (visited.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        return false;
    }
}
