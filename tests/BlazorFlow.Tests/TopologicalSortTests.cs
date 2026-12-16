using BlazorFlow.Core.Algorithms;
using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Tests;

public class TopologicalSortTests
{
    [Fact]
    public void Sort_LinearDag_ReturnsExpectedDependencyOrder()
    {
        var graph = new FlowGraph();
        graph.AddNode(new NodeModel { Id = "A" });
        graph.AddNode(new NodeModel { Id = "B" });
        graph.AddNode(new NodeModel { Id = "C" });

        graph.AddEdge(new EdgeModel { SourceNodeId = "A", TargetNodeId = "B" });
        graph.AddEdge(new EdgeModel { SourceNodeId = "B", TargetNodeId = "C" });

        var result = TopologicalSorter.Sort(graph);

        Assert.True(result.IsAcyclic);
        Assert.Equal(["A", "B", "C"], result.OrderedNodeIds);
        Assert.Empty(result.CycleNodeIds);
    }

    [Fact]
    public void Sort_DiamondDag_PlacesStartBeforeBranchesAndEndAfterBranches()
    {
        var graph = new FlowGraph();
        graph.AddNode(new NodeModel { Id = "Start" });
        graph.AddNode(new NodeModel { Id = "Left" });
        graph.AddNode(new NodeModel { Id = "Right" });
        graph.AddNode(new NodeModel { Id = "Join" });

        graph.AddEdge(new EdgeModel { SourceNodeId = "Start", TargetNodeId = "Left" });
        graph.AddEdge(new EdgeModel { SourceNodeId = "Start", TargetNodeId = "Right" });
        graph.AddEdge(new EdgeModel { SourceNodeId = "Left", TargetNodeId = "Join" });
        graph.AddEdge(new EdgeModel { SourceNodeId = "Right", TargetNodeId = "Join" });

        var result = TopologicalSorter.Sort(graph);

        Assert.True(result.IsAcyclic);
        Assert.Equal("Start", result.OrderedNodeIds[0]);
        Assert.Equal("Join", result.OrderedNodeIds[^1]);
    }

    [Fact]
    public void Sort_CyclicGraph_DetectsCycleAndIdentifiesCycleNodes()
    {
        var graph = new FlowGraph();
        graph.AddNode(new NodeModel { Id = "Entry" });
        graph.AddNode(new NodeModel { Id = "A" });
        graph.AddNode(new NodeModel { Id = "B" });

        graph.AddEdge(new EdgeModel { SourceNodeId = "Entry", TargetNodeId = "A" });
        graph.AddEdge(new EdgeModel { SourceNodeId = "A", TargetNodeId = "B" });
        graph.AddEdge(new EdgeModel { SourceNodeId = "B", TargetNodeId = "A" });

        var result = TopologicalSorter.Sort(graph);

        Assert.False(result.IsAcyclic);
        Assert.True(TopologicalSorter.HasCycle(graph));
        Assert.Contains("A", result.CycleNodeIds);
        Assert.Contains("B", result.CycleNodeIds);
        Assert.DoesNotContain("Entry", result.CycleNodeIds);
    }

    [Fact]
    public void WouldCreateCycle_DetectsDirectIndirectAndSelfCycles()
    {
        var graph = new FlowGraph();
        graph.AddNode(new NodeModel { Id = "A" });
        graph.AddNode(new NodeModel { Id = "B" });
        graph.AddNode(new NodeModel { Id = "C" });

        graph.AddEdge(new EdgeModel { SourceNodeId = "A", TargetNodeId = "B" });
        graph.AddEdge(new EdgeModel { SourceNodeId = "B", TargetNodeId = "C" });

        Assert.True(TopologicalSorter.WouldCreateCycle(graph, "A", "A"));
        Assert.True(TopologicalSorter.WouldCreateCycle(graph, "B", "A"));
        Assert.True(TopologicalSorter.WouldCreateCycle(graph, "C", "A"));
        Assert.False(TopologicalSorter.WouldCreateCycle(graph, "A", "C"));
    }
}
