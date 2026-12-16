using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Tests;

public class FlowGraphTests
{
    private sealed record AgentData(string Name);

    [Fact]
    public void AddNode_SupportsHeterogeneousTypedAndUntypedNodes()
    {
        var graph = new FlowGraph();

        var genericNode = new NodeModel<AgentData>
        {
            Id = "agent-1",
            Type = "llm",
            X = 100,
            Y = 200,
            Data = new AgentData("Planner")
        };
        genericNode.AddPort(PortType.Output, PortAlignment.Right, "prompt");

        var baseNode = new NodeModel
        {
            Id = "note-1",
            Type = "sticky",
            X = 400,
            Y = 200
        };

        graph.AddNode(genericNode);
        graph.AddNode(baseNode);

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Equal(2, graph.Version);
        Assert.True(graph.TryGetNode("agent-1", out var resolved));
        Assert.IsType<NodeModel<AgentData>>(resolved);
        Assert.Equal("agent-1", resolved!.Ports[0].NodeId);
    }

    [Fact]
    public void AddNode_DuplicateId_ThrowsInvalidOperationException()
    {
        var graph = new FlowGraph();
        graph.AddNode(new NodeModel { Id = "dup" });

        Assert.Throws<InvalidOperationException>(() => graph.AddNode(new NodeModel { Id = "dup" }));
    }

    [Fact]
    public void RemoveNode_AlsoRemovesConnectedEdges()
    {
        var graph = new FlowGraph();
        var n1 = graph.AddNode(new NodeModel { Id = "n1" });
        var n2 = graph.AddNode(new NodeModel { Id = "n2" });
        var n3 = graph.AddNode(new NodeModel { Id = "n3" });

        var p1 = n1.AddPort(PortType.Output, PortAlignment.Right);
        var p2In = n2.AddPort(PortType.Input, PortAlignment.Left);
        var p2Out = n2.AddPort(PortType.Output, PortAlignment.Right);
        var p3 = n3.AddPort(PortType.Input, PortAlignment.Left);

        graph.AddEdge(new EdgeModel { Id = "e1", SourceNodeId = n1.Id, SourcePortId = p1.Id, TargetNodeId = n2.Id, TargetPortId = p2In.Id });
        graph.AddEdge(new EdgeModel { Id = "e2", SourceNodeId = n2.Id, SourcePortId = p2Out.Id, TargetNodeId = n3.Id, TargetPortId = p3.Id });

        var removed = graph.RemoveNode("n2");

        Assert.True(removed);
        Assert.Equal(2, graph.Nodes.Count);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void SetViewport_IncrementsVersionOnlyWhenChanged()
    {
        var graph = new FlowGraph();
        var initialVersion = graph.Version;

        Assert.True(graph.SetViewport(new ViewportState(120, -40, 1.5)));
        Assert.Equal(initialVersion + 1, graph.Version);

        Assert.False(graph.SetViewport(new ViewportState(120, -40, 1.5)));
        Assert.Equal(initialVersion + 1, graph.Version);
    }
}
