using BlazorFlow.Core.Algorithms;
using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;

namespace BlazorFlow.Tests;

public class ValidationEngineTests
{
    [Fact]
    public void TryConnect_ValidCompatiblePorts_CreatesEdge()
    {
        var controller = new FlowController();
        var n1 = controller.AddNode(new NodeModel { Id = "n1" });
        var n2 = controller.AddNode(new NodeModel { Id = "n2" });
        var pOut = n1.AddPort(PortType.Output, PortAlignment.Right, "prompt");
        var pIn = n2.AddPort(PortType.Input, PortAlignment.Left, "prompt");

        var ok = controller.TryConnect(new ConnectionArgs(n1.Id, pOut.Id, n2.Id, pIn.Id), out var edge, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.NotNull(edge);
        Assert.Single(controller.Graph.Edges);
    }

    [Fact]
    public void TryConnect_IncompatibleDataTypes_IsRejectedUnlessWildcard()
    {
        var controller = new FlowController();
        var n1 = controller.AddNode(new NodeModel { Id = "n1" });
        var n2 = controller.AddNode(new NodeModel { Id = "n2" });
        var pJson = n1.AddPort(PortType.Output, PortAlignment.Right, "json");
        var pPrompt = n2.AddPort(PortType.Input, PortAlignment.Left, "prompt");
        var pAny = n2.AddPort(PortType.Input, PortAlignment.Left, "any");

        var rejected = controller.TryConnect(new ConnectionArgs(n1.Id, pJson.Id, n2.Id, pPrompt.Id), out _, out var error);
        Assert.False(rejected);
        Assert.Contains("Incompatible", error, StringComparison.OrdinalIgnoreCase);

        var accepted = controller.TryConnect(new ConnectionArgs(n1.Id, pJson.Id, n2.Id, pAny.Id), out var edge, out _);
        Assert.True(accepted);
        Assert.NotNull(edge);
    }

    [Fact]
    public void TryConnect_CycleViolation_RejectedWhenPreventCyclesEnabled()
    {
        var controller = new FlowController();
        var a = controller.AddNode(new NodeModel { Id = "A" });
        var b = controller.AddNode(new NodeModel { Id = "B" });
        var aIn = a.AddPort(PortType.Input, PortAlignment.Left, "text");
        var aOut = a.AddPort(PortType.Output, PortAlignment.Right, "text");
        var bIn = b.AddPort(PortType.Input, PortAlignment.Left, "text");
        var bOut = b.AddPort(PortType.Output, PortAlignment.Right, "text");

        Assert.True(controller.TryConnect(new ConnectionArgs(a.Id, aOut.Id, b.Id, bIn.Id), out _, out _));

        ConnectionRejectedArgs? rejectedEvent = null;
        controller.ConnectionRejected += args => rejectedEvent = args;

        var cycleAttempt = controller.TryConnect(new ConnectionArgs(b.Id, bOut.Id, a.Id, aIn.Id), out _, out var error);

        Assert.False(cycleAttempt);
        Assert.Contains("cycle", error, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(rejectedEvent);

        // When DAG enforcement is disabled, the feedback loop is allowed
        controller.Validator.Options.PreventCycles = false;
        Assert.True(controller.TryConnect(new ConnectionArgs(b.Id, bOut.Id, a.Id, aIn.Id), out _, out _));
    }

    [Fact]
    public void TryConnect_MaxConnectionsReached_IsRejected()
    {
        var controller = new FlowController();
        var n1 = controller.AddNode(new NodeModel { Id = "n1" });
        var n2 = controller.AddNode(new NodeModel { Id = "n2" });
        var n3 = controller.AddNode(new NodeModel { Id = "n3" });

        var p1 = n1.AddPort(PortType.Output, PortAlignment.Right, "text");
        var p2 = n2.AddPort(PortType.Output, PortAlignment.Right, "text");
        var pIn = n3.AddPort(PortType.Input, PortAlignment.Left, "text", maxConnections: 1);

        Assert.True(controller.TryConnect(new ConnectionArgs(n1.Id, p1.Id, n3.Id, pIn.Id), out _, out _));
        var second = controller.TryConnect(new ConnectionArgs(n2.Id, p2.Id, n3.Id, pIn.Id), out _, out var error);

        Assert.False(second);
        Assert.Contains("maximum", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryConnect_WrongDirectionOrDuplicate_IsRejected()
    {
        var controller = new FlowController();
        var n1 = controller.AddNode(new NodeModel { Id = "n1" });
        var n2 = controller.AddNode(new NodeModel { Id = "n2" });

        var pIn1 = n1.AddPort(PortType.Input, PortAlignment.Left, "text");
        var pOut1 = n1.AddPort(PortType.Output, PortAlignment.Right, "text");
        var pIn2 = n2.AddPort(PortType.Input, PortAlignment.Left, "text");

        Assert.False(controller.TryConnect(new ConnectionArgs(n1.Id, pIn1.Id, n2.Id, pIn2.Id), out _, out _));
        Assert.True(controller.TryConnect(new ConnectionArgs(n1.Id, pOut1.Id, n2.Id, pIn2.Id), out _, out _));
        Assert.False(controller.TryConnect(new ConnectionArgs(n1.Id, pOut1.Id, n2.Id, pIn2.Id), out _, out _));
    }

    [Fact]
    public void DeleteSelection_RemovesSelectedEdgesAndNodes()
    {
        var controller = new FlowController();
        var n1 = controller.AddNode(new NodeModel { Id = "n1" });
        var n2 = controller.AddNode(new NodeModel { Id = "n2" });
        var p1 = n1.AddPort(PortType.Output, PortAlignment.Right, "text");
        var p2 = n2.AddPort(PortType.Input, PortAlignment.Left, "text");

        Assert.True(controller.TryConnect(new ConnectionArgs(n1.Id, p1.Id, n2.Id, p2.Id), out var edge, out _));

        controller.SelectElements([], [edge!.Id]);
        var deletedEdgeOnly = controller.DeleteSelection();

        Assert.Single(deletedEdgeOnly.EdgeIds);
        Assert.Empty(deletedEdgeOnly.NodeIds);
        Assert.Empty(controller.Graph.Edges);
        Assert.Equal(2, controller.Graph.Nodes.Count);

        controller.SelectElements([n1.Id], []);
        var deletedNode = controller.DeleteSelection();

        Assert.Single(deletedNode.NodeIds);
        Assert.Single(controller.Graph.Nodes);
    }
}
