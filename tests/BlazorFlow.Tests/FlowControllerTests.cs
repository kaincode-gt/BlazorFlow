using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;

namespace BlazorFlow.Tests;

public class FlowControllerTests
{
    [Fact]
    public void ApplyClientNodesMoved_UpdatesCoordinatesAndRaisesEvents()
    {
        var controller = new FlowController();
        var node = controller.AddNode(new NodeModel { Id = "n1", X = 10, Y = 20, IsDragging = true });

        IReadOnlyList<NodeMovedArgs>? received = null;
        controller.NodesMoved += args => received = args;

        controller.ApplyClientNodesMoved([new NodeMovedArgs("n1", 250, 320)]);

        Assert.Equal(250, node.X);
        Assert.Equal(320, node.Y);
        Assert.False(node.IsDragging);
        Assert.NotNull(received);
        Assert.Single(received!);
    }

    [Fact]
    public void SetViewport_FromClient_RaisesViewportChangedWithoutLoopingGraphChanged()
    {
        var controller = new FlowController();
        var graphChangedCount = 0;
        ViewportState? latestViewport = null;

        controller.GraphChanged += () => graphChangedCount++;
        controller.ViewportChanged += vp => latestViewport = vp;

        controller.SetViewport(new ViewportState(50, 75, 1.25), fromClient: true);

        Assert.Equal(0, graphChangedCount);
        Assert.Equal(new ViewportState(50, 75, 1.25), latestViewport);
    }

    [Fact]
    public void CreateSnapshotBatch_ProducesConsistentDto()
    {
        var controller = new FlowController();
        controller.SetViewport(new ViewportState(10, 20, 0.8));
        controller.AddNode(new NodeModel { Id = "n1", X = 100, Y = 150, Width = 220, Height = 120 });

        var batch = controller.CreateSnapshotBatch();

        Assert.Equal(controller.Graph.Version, batch.Version);
        Assert.NotNull(batch.Viewport);
        Assert.Equal(0.8, batch.Viewport!.Zoom);
        Assert.Single(batch.Nodes!);
        Assert.Equal("n1", batch.Nodes![0].Id);
    }
}
