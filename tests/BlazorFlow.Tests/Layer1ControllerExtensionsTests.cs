using System.Text.Json;
using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;

namespace BlazorFlow.Tests;

public class Layer1ControllerExtensionsTests
{
    private sealed record SamplePayload(string Title, double Gain);

    [Fact]
    public void SetNodeExecutionState_UpdatesModelClampsProgressAndDoesNotRecordHistory()
    {
        var controller = new FlowController();
        var node = controller.AddNode(new NodeModel { Id = "n1" }, recordHistory: false);

        NodeExecutionStateChangedArgs? lastEvent = null;
        var graphChangedCount = 0;
        controller.NodeExecutionStateChanged += args => lastEvent = args;
        controller.GraphChanged += () => graphChangedCount++;

        var changed = controller.SetNodeExecutionState("n1", NodeExecutionState.Running, progress: 1.45, message: "Processing");

        Assert.True(changed);
        Assert.Equal(NodeExecutionState.Running, node.ExecutionState);
        Assert.Equal(1.0, node.ExecutionProgress);
        Assert.Equal("Processing", node.ExecutionMessage);
        Assert.Equal(1, node.RenderVersion);
        Assert.Equal(1, graphChangedCount);
        Assert.False(controller.CanUndo);
        Assert.NotNull(lastEvent);
        Assert.Equal(NodeExecutionState.Idle, lastEvent!.PreviousState);
        Assert.Equal(NodeExecutionState.Running, lastEvent.State);
        Assert.Equal(1.0, lastEvent.Progress);

        // No-op when identical state is applied
        Assert.False(controller.SetNodeExecutionState("n1", NodeExecutionState.Running, progress: 1.0, message: "Processing"));
        Assert.Equal(1, graphChangedCount);

        // Negative progress clamps to 0.0; NaN resets to null
        Assert.True(controller.SetNodeExecutionState("n1", NodeExecutionState.Running, progress: -0.25));
        Assert.Equal(0.0, node.ExecutionProgress);

        Assert.True(controller.SetNodeExecutionState("n1", NodeExecutionState.Error, progress: double.NaN, message: "Boom"));
        Assert.Null(node.ExecutionProgress);
        Assert.Equal(NodeExecutionState.Error, node.ExecutionState);
        Assert.Equal("Boom", node.ExecutionMessage);
    }

    [Fact]
    public void ResetExecutionStates_ResetsAllNodesInSingleCoalescedGraphBatch()
    {
        var controller = new FlowController();
        var n1 = controller.AddNode(new NodeModel { Id = "n1" }, recordHistory: false);
        var n2 = controller.AddNode(new NodeModel { Id = "n2" }, recordHistory: false);

        controller.SetNodeExecutionState("n1", NodeExecutionState.Completed, progress: 1.0);
        controller.SetNodeExecutionState("n2", NodeExecutionState.Error, message: "Failed");

        var graphChangedCount = 0;
        var stateEvents = new List<NodeExecutionStateChangedArgs>();
        controller.GraphChanged += () => graphChangedCount++;
        controller.NodeExecutionStateChanged += args => stateEvents.Add(args);

        controller.ResetExecutionStates();

        Assert.Equal(NodeExecutionState.Idle, n1.ExecutionState);
        Assert.Null(n1.ExecutionProgress);
        Assert.Equal(NodeExecutionState.Idle, n2.ExecutionState);
        Assert.Null(n2.ExecutionMessage);
        Assert.Equal(2, stateEvents.Count);
        Assert.Equal(1, graphChangedCount);
    }

    [Fact]
    public void CreateSnapshotBatch_IncludesExecutionStateAndProgress_AndRoundTripsWithSourceGenJson()
    {
        var controller = new FlowController();
        controller.AddNode(new NodeModel { Id = "n1" }, recordHistory: false);
        controller.SetNodeExecutionState("n1", NodeExecutionState.Running, progress: 0.65);

        var batch = controller.CreateSnapshotBatch();
        var json = JsonSerializer.Serialize(batch, BlazorFlowJsonContext.Default.GraphBatchDto);
        var restored = JsonSerializer.Deserialize(json, BlazorFlowJsonContext.Default.GraphBatchDto);

        Assert.NotNull(restored);
        Assert.Single(restored!.Nodes!);
        Assert.Equal("Running", restored.Nodes![0].ExecutionState);
        Assert.Equal(0.65, restored.Nodes[0].ExecutionProgress);
    }

    [Fact]
    public void NotifyNodeDataChanged_MarksDirtyRaisesEventsAndRespectsRunBatchCoalescing()
    {
        var controller = new FlowController();
        var node = controller.AddNode(new NodeModel<SamplePayload>
        {
            Id = "n1",
            Data = new SamplePayload("Initial", 1.0)
        }, recordHistory: false);

        var changedNodeIds = new List<string>();
        var details = new List<NodeDataChangedArgs>();
        var graphChangedCount = 0;

        controller.NodeDataChanged += id => changedNodeIds.Add(id);
        controller.NodeDataUpdated += args => details.Add(args);
        controller.GraphChanged += () => graphChangedCount++;

        Assert.False(controller.NotifyNodeDataChanged("missing-node"));
        Assert.True(controller.NotifyNodeDataChanged("n1", nameof(SamplePayload.Title)));

        Assert.Equal(1, node.RenderVersion);
        Assert.Equal(["n1"], changedNodeIds);
        Assert.Single(details);
        Assert.Equal(nameof(SamplePayload.Title), details[0].PropertyName);
        Assert.Equal(0, graphChangedCount);

        changedNodeIds.Clear();
        details.Clear();

        controller.RunBatch(() =>
        {
            controller.NotifyNodeDataChanged("n1", "Gain");
            controller.NotifyNodeDataChanged("n1", "Title");
            Assert.Empty(changedNodeIds);
        });

        Assert.Equal(["n1"], changedNodeIds);
        Assert.Single(details);
        Assert.Equal("Title", details[0].PropertyName);
        Assert.Equal(3, node.RenderVersion);
    }

    [Fact]
    public void UpdateNodeData_SupportsUndoRedoAndNotifiesNodeDataChanged()
    {
        var controller = new FlowController();
        var node = new NodeModel<SamplePayload>
        {
            Id = "n1",
            Data = new SamplePayload("V1", 0.5)
        };
        controller.AddNode(node, recordHistory: false);

        var notifications = new List<string>();
        controller.NodeDataChanged += id => notifications.Add(id);

        Assert.True(controller.UpdateNodeData("n1", new SamplePayload("V2", 1.5), recordHistory: true, propertyName: "Gain"));
        Assert.Equal("V2", node.Data.Title);
        Assert.Equal(1.5, node.Data.Gain);
        Assert.Single(notifications);
        Assert.True(controller.CanUndo);

        // Identical value is a no-op
        Assert.False(controller.UpdateNodeData("n1", new SamplePayload("V2", 1.5), recordHistory: true));
        Assert.Single(notifications);

        Assert.True(controller.Undo());
        Assert.Equal("V1", node.Data.Title);
        Assert.Equal(0.5, node.Data.Gain);
        Assert.Equal(2, notifications.Count);

        Assert.True(controller.Redo());
        Assert.Equal("V2", node.Data.Title);
        Assert.Equal(1.5, node.Data.Gain);
        Assert.Equal(3, notifications.Count);
    }
}
