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
