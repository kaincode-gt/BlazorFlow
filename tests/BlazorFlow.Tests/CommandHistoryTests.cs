using BlazorFlow.Core.Commands;
using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;

namespace BlazorFlow.Tests;

public class CommandHistoryTests
{
    [Fact]
    public void UndoAndRedo_AddMoveConnectAndDelete_RestoresExactTopology()
    {
        var controller = new FlowController();

        var n1 = new NodeModel { Id = "n1", X = 10, Y = 20 };
        var pOut = n1.AddPort(PortType.Output, PortAlignment.Right, "text");
        var n2 = new NodeModel { Id = "n2", X = 200, Y = 40 };
        var pIn = n2.AddPort(PortType.Input, PortAlignment.Left, "text");

        controller.AddNode(n1);
        controller.AddNode(n2);
        Assert.True(controller.TryConnect(new ConnectionArgs(n1.Id, pOut.Id, n2.Id, pIn.Id), out _, out _));

        // Move both nodes in one batch
        controller.ApplyClientNodesMoved([
            new NodeMovedArgs("n1", 100, 120),
            new NodeMovedArgs("n2", 300, 140)
        ]);

        // Delete n1 (should also remove incident edge)
        controller.SelectElements(["n1"], []);
        controller.DeleteSelection();

        Assert.Single(controller.Graph.Nodes);
        Assert.Empty(controller.Graph.Edges);

        // Undo Delete -> restores n1 AND its incident edge
        Assert.True(controller.Undo());
        Assert.Equal(2, controller.Graph.Nodes.Count);
        Assert.Single(controller.Graph.Edges);

        // Undo Move -> restores original coordinates
        Assert.True(controller.Undo());
        Assert.Equal(10, n1.X);
        Assert.Equal(20, n1.Y);
        Assert.Equal(200, n2.X);
        Assert.Equal(40, n2.Y);

        // Undo Connect -> removes edge
        Assert.True(controller.Undo());
        Assert.Empty(controller.Graph.Edges);

        // Redo Connect -> restores edge
        Assert.True(controller.Redo());
        Assert.Single(controller.Graph.Edges);

        // Redo Move -> restores moved coordinates
        Assert.True(controller.Redo());
        Assert.Equal(100, n1.X);
        Assert.Equal(300, n2.X);
    }

    [Fact]
    public void CommandHistory_EnforcesMaxDepthAndClearsRedoOnNewAction()
    {
        var history = new CommandHistory(maxDepth: 2);
        var controller = new FlowController(history: history);

        controller.AddNode(new NodeModel { Id = "n1" });
        controller.AddNode(new NodeModel { Id = "n2" });
        controller.AddNode(new NodeModel { Id = "n3" });

        Assert.Equal(2, history.UndoCount);

        Assert.True(controller.Undo());
        Assert.True(controller.CanRedo);

        // New mutation clears redo stack
        controller.AddNode(new NodeModel { Id = "n4" });
        Assert.False(controller.CanRedo);
        Assert.Equal(0, history.RedoCount);
    }
}
