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
