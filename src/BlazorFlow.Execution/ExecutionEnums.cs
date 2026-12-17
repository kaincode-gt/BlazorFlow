namespace BlazorFlow.Execution;

/// <summary>
/// Controls how <see cref="FlowExecutionEngine"/> reacts to data and topology changes.
/// </summary>
public enum ExecutionMode
{
    /// <summary>
    /// Nodes are only executed when explicitly triggered via <c>RunAllAsync</c>, <c>RunDirtyAsync</c>,
    /// <c>RunToNodeAsync</c>, or <c>StepNextAsync</c>.
    /// </summary>
    Manual,

    /// <summary>
    /// Automatically re-executes dirty branches in topological order after a configurable debounce window,
    /// cooperatively cancelling any in-flight automatic run if new edits arrive.
    /// </summary>
    Auto,

    /// <summary>
    /// Tracks dirty branches without running automatically, intended for interactive debugging
    /// via <c>StepNextAsync</c> and <c>RunToNodeAsync</c>.
    /// </summary>
    StepByStep
}

/// <summary>
/// Controls what happens when a node's <c>Type</c> has no matching <see cref="INodeExecutor"/> registered.
/// </summary>
public enum MissingExecutorBehavior
{
    /// <summary>
    /// Treats the node as a no-op that completes with empty outputs (useful for passive/comment nodes).
    /// </summary>
    SkipAsCompleted,

    /// <summary>
    /// Fails the node with an <see cref="InvalidOperationException"/>.
    /// </summary>
    Fail
}

/// <summary>
/// Overall outcome of a <see cref="FlowExecutionEngine"/> run.
/// </summary>
public enum ExecutionRunStatus
{
    Completed,
    Failed,
    Cancelled,
    CycleDetected
}
