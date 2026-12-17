using System.Text.Json;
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
    public void ApplyClientNodesResized_UpdatesDimensionsOnlyWhenDeltaIsSignificant()
    {
        var controller = new FlowController();
        var node = controller.AddNode(new NodeModel { Id = "n1", Width = 200, Height = 100 });

        var resizedEvents = 0;
        controller.NodesResized += _ => resizedEvents++;

        controller.ApplyClientNodesResized([new NodeResizedArgs("n1", 200.2, 100.1)]);
        Assert.Equal(0, resizedEvents);

        controller.ApplyClientNodesResized([new NodeResizedArgs("n1", 248, 184)]);
        Assert.Equal(1, resizedEvents);
        Assert.Equal(248, node.Width);
        Assert.Equal(184, node.Height);
    }

    [Fact]
    public void SelectionMethods_UpdateNodeFlagsAndAvoidRedundantGraphLoops()
    {
        var controller = new FlowController();
        var n1 = controller.AddNode(new NodeModel { Id = "n1" });
        var n2 = controller.AddNode(new NodeModel { Id = "n2" });

        var graphChangedCount = 0;
        IReadOnlyList<string>? lastSelection = null;
        controller.GraphChanged += () => graphChangedCount++;
        controller.SelectionChanged += ids => lastSelection = ids;

        controller.ApplyClientSelectionChanged(["n1", "n2"]);
        Assert.Equal(0, graphChangedCount);
        Assert.True(n1.IsSelected);
        Assert.True(n2.IsSelected);
        Assert.Equal(2, lastSelection!.Count);

        controller.ClearSelection();
        Assert.Equal(1, graphChangedCount);
        Assert.False(n1.IsSelected);
        Assert.False(n2.IsSelected);
        Assert.Empty(lastSelection!);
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
        controller.AddNode(new NodeModel { Id = "n1", X = 100, Y = 150, Width = 220, Height = 120, IsSelected = true });

        var batch = controller.CreateSnapshotBatch();

        Assert.Equal(controller.Graph.Version, batch.Version);
        Assert.NotNull(batch.Viewport);
        Assert.Equal(0.8, batch.Viewport!.Zoom);
        Assert.Single(batch.Nodes!);
        Assert.Equal("n1", batch.Nodes![0].Id);
        Assert.True(batch.Nodes![0].IsSelected);
    }

    [Fact]
    public void RunBatch_CoalescesBulkMutationsAndNestedBatchesIntoSingleNotification()
    {
        var controller = new FlowController();
        var graphChangedCount = 0;
        var historyChangedCount = 0;

        controller.GraphChanged += () => graphChangedCount++;
        controller.HistoryChanged += () => historyChangedCount++;

        controller.RunBatch(() =>
        {
            for (var i = 0; i < 1500; i++)
            {
                controller.AddNode(new NodeModel { Id = $"n-{i}", X = i * 10, Y = 0 }, recordHistory: false);
            }

            controller.RunBatch(() =>
            {
                controller.AddNode(new NodeModel { Id = "n-nested" }, recordHistory: true);
            });

            // Deferred until outermost RunBatch finishes
            Assert.Equal(0, graphChangedCount);
            Assert.Equal(0, historyChangedCount);
        });

        Assert.Equal(1501, controller.Graph.Nodes.Count);
        Assert.Equal(1, graphChangedCount);
        Assert.Equal(1, historyChangedCount);
    }

    [Fact]
    public void NodeModel_MarkDirty_IncrementsRenderVersion()
    {
        var node = new NodeModel { Id = "n1" };
        Assert.Equal(0, node.RenderVersion);

        node.MarkDirty();
        node.MarkDirty();

        Assert.Equal(2, node.RenderVersion);
    }

    [Fact]
    public void VirtualizationDtos_RoundTripWithSourceGeneratedJsonContext()
    {
        var options = new VirtualizationOptionsDto(true, 240, 0.35, 200);
        var optionsJson = JsonSerializer.Serialize(options, BlazorFlowJsonContext.Default.VirtualizationOptionsDto);
        var restoredOptions = JsonSerializer.Deserialize(optionsJson, BlazorFlowJsonContext.Default.VirtualizationOptionsDto);
        Assert.Equal(options, restoredOptions);

        var visibility = new VisibilityChangedArgs(["n1", "n2"], IsLodActive: false, TotalNodes: 1500);
        var visibilityJson = JsonSerializer.Serialize(visibility, BlazorFlowJsonContext.Default.VisibilityChangedArgs);
        var restoredVisibility = JsonSerializer.Deserialize(visibilityJson, BlazorFlowJsonContext.Default.VisibilityChangedArgs);

        Assert.NotNull(restoredVisibility);
        Assert.Equal(["n1", "n2"], restoredVisibility!.NodeIds);
        Assert.False(restoredVisibility.IsLodActive);
        Assert.Equal(1500, restoredVisibility.TotalNodes);
    }
}
