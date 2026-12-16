using BlazorFlow.Core.Graph;

namespace BlazorFlow.Core.Commands;

/// <summary>
/// Bounded transactional Undo/Redo stack for graph commands.
/// </summary>
public sealed class CommandHistory
{
    private readonly LinkedList<IFlowCommand> _undoStack = new();
    private readonly Stack<IFlowCommand> _redoStack = new();

    public int MaxDepth { get; }
    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public int UndoCount => _undoStack.Count;
    public int RedoCount => _redoStack.Count;

    public event Action? Changed;

    public CommandHistory(int maxDepth = 100)
    {
        if (maxDepth < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDepth), "MaxDepth must be at least 1.");
        }

        MaxDepth = maxDepth;
    }

    public void Execute(IFlowCommand command, FlowGraph graph)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(graph);

        command.Execute(graph);
        PushExecuted(command);
    }

    public void PushExecuted(IFlowCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        _undoStack.AddLast(command);
        while (_undoStack.Count > MaxDepth)
        {
            _undoStack.RemoveFirst();
        }

        _redoStack.Clear();
        Changed?.Invoke();
    }

    public bool Undo(FlowGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        if (_undoStack.Last is null)
        {
            return false;
        }

        var command = _undoStack.Last.Value;
        _undoStack.RemoveLast();
        command.Undo(graph);
        _redoStack.Push(command);
        Changed?.Invoke();
        return true;
    }

    public bool Redo(FlowGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        if (_redoStack.Count == 0)
        {
            return false;
        }

        var command = _redoStack.Pop();
        command.Execute(graph);
        _undoStack.AddLast(command);
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        if (_undoStack.Count == 0 && _redoStack.Count == 0)
        {
            return;
        }

        _undoStack.Clear();
        _redoStack.Clear();
        Changed?.Invoke();
    }
}
