namespace BlazorFlow.Execution;

/// <summary>
/// Configuration options for <see cref="FlowExecutionEngine"/>.
/// </summary>
public sealed class FlowExecutionOptions
{
    /// <summary>
    /// Initial execution mode (<see cref="ExecutionMode.Manual"/>, <see cref="ExecutionMode.Auto"/>, or <see cref="ExecutionMode.StepByStep"/>).
    /// </summary>
    public ExecutionMode Mode { get; set; } = ExecutionMode.Manual;

    /// <summary>
    /// Debounce window applied before starting an automatic re-execution in <see cref="ExecutionMode.Auto"/>.
    /// </summary>
    public TimeSpan AutoRunDebounce { get; set; } = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// When <c>true</c>, automatically pushes <see cref="Core.Models.NodeExecutionState"/> and progress updates
    /// onto <see cref="Core.Graph.FlowController"/> so the visual canvas reflects live execution status.
    /// </summary>
    public bool SyncControllerVisualState { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, independent graph branches continue executing even if another branch fails
    /// (descendants of a failed node are always skipped). When <c>false</c>, the run stops at the first error.
    /// </summary>
    public bool ContinueOnError { get; set; }

    /// <summary>
    /// Behavior when a node's <c>Type</c> has no registered <see cref="INodeExecutor"/> and no fallback executor.
    /// </summary>
    public MissingExecutorBehavior MissingExecutorBehavior { get; set; } = MissingExecutorBehavior.SkipAsCompleted;

    /// <summary>
    /// Optional <see cref="IServiceProvider"/> exposed through <see cref="NodeExecutionContext.Services"/>.
    /// </summary>
    public IServiceProvider? Services { get; set; }
}
