using BlazorFlow.Core.Graph;

namespace BlazorFlow.Core.Commands;

/// <summary>
/// Represents a reversible graph mutation in the Cold Path.
/// </summary>
public interface IFlowCommand
{
    string Description { get; }
    void Execute(FlowGraph graph);
    void Undo(FlowGraph graph);
}

/// <summary>
/// Optional interface for commands that mutate node payload data so <see cref="Graph.FlowController"/>
/// can notify <c>NodeDataChanged</c> automatically on Undo/Redo.
/// </summary>
public interface INodeDataCommand : IFlowCommand
{
    IReadOnlyList<string> AffectedNodeIds { get; }
}

/// <summary>
/// Optional interface for commands that can coalesce consecutive rapid edits (such as dragging a slider
/// or moving a Bézier control point) into a single Undo/Redo entry.
/// </summary>
public interface IMergeableFlowCommand : IFlowCommand
{
    /// <summary>
    /// Attempts to absorb <paramref name="nextCommand"/> into this command.
    /// Returns <c>true</c> if merged so <see cref="CommandHistory"/> keeps a single undo entry.
    /// </summary>
    bool TryMergeWith(IFlowCommand nextCommand);
}
