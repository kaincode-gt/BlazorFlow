using BlazorFlow.Core.Models;

namespace BlazorFlow.Execution;

public sealed record NodeExecutionEventArgs(
    string NodeId,
    string NodeType,
    DateTimeOffset Timestamp);

public sealed record NodeProgressEventArgs(
    string NodeId,
    double Progress,
    string? Message = null);

public sealed record NodeCompletedEventArgs(
    string NodeId,
    string NodeType,
    TimeSpan Duration,
    IReadOnlyDictionary<string, object?> Outputs,
    string? Message = null);

public sealed record NodeFailedEventArgs(
    string NodeId,
    string NodeType,
    TimeSpan Duration,
    Exception Exception);

public sealed record ExecutionRunSummary(
    ExecutionRunStatus Status,
    IReadOnlyList<string> ExecutedNodeIds,
    IReadOnlyList<string> CachedNodeIds,
    IReadOnlyList<string> FailedNodeIds,
    IReadOnlyList<string> SkippedNodeIds,
    TimeSpan TotalDuration,
    IReadOnlyList<string>? CycleNodeIds = null);

public sealed record StepExecutionResult(
    bool Executed,
    string? NodeId,
    NodeExecutionState State,
    bool HasMoreSteps,
    int RemainingCount,
    Exception? Error = null);
