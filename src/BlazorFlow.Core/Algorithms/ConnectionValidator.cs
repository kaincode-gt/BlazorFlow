using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;

namespace BlazorFlow.Core.Algorithms;

public sealed record ConnectionValidationResult(bool IsValid, string? Reason = null)
{
    public static ConnectionValidationResult Valid { get; } = new(true, null);
    public static ConnectionValidationResult Invalid(string reason) => new(false, reason);
}

public sealed class ConnectionValidatorOptions
{
    public bool PreventCycles { get; set; } = true;
    public bool PreventSelfLoops { get; set; } = true;
    public bool EnforcePortDirection { get; set; } = true;
    public bool EnforceDataTypes { get; set; } = true;
    public bool EnforceMaxConnections { get; set; } = true;
    public bool AllowDuplicateEdges { get; set; }
    public Func<PortModel, PortModel, bool>? DataTypeMatcher { get; set; }
    public Func<FlowGraph, ConnectionArgs, ConnectionValidationResult>? CustomValidator { get; set; }
}

/// <summary>
/// Authoritative C# validation engine for port connections (direction, semantic types, capacity, and DAG acyclicity).
/// </summary>
public sealed class ConnectionValidator
{
    public ConnectionValidatorOptions Options { get; }

    public ConnectionValidator(ConnectionValidatorOptions? options = null)
    {
        Options = options ?? new ConnectionValidatorOptions();
    }

    public ConnectionValidationResult Validate(FlowGraph graph, ConnectionArgs args)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(args);

        if (!graph.TryGetNode(args.SourceNodeId, out var sourceNode) || sourceNode is null)
        {
            return ConnectionValidationResult.Invalid($"Source node '{args.SourceNodeId}' does not exist.");
        }

        if (!graph.TryGetNode(args.TargetNodeId, out var targetNode) || targetNode is null)
        {
            return ConnectionValidationResult.Invalid($"Target node '{args.TargetNodeId}' does not exist.");
        }

        var sourcePort = sourceNode.Ports.FirstOrDefault(p => string.Equals(p.Id, args.SourcePortId, StringComparison.Ordinal));
        if (sourcePort is null)
        {
            return ConnectionValidationResult.Invalid($"Source port '{args.SourcePortId}' was not found on node '{sourceNode.Id}'.");
        }

        var targetPort = targetNode.Ports.FirstOrDefault(p => string.Equals(p.Id, args.TargetPortId, StringComparison.Ordinal));
        if (targetPort is null)
        {
            return ConnectionValidationResult.Invalid($"Target port '{args.TargetPortId}' was not found on node '{targetNode.Id}'.");
        }

        if (Options.PreventSelfLoops && string.Equals(sourceNode.Id, targetNode.Id, StringComparison.Ordinal))
        {
            return ConnectionValidationResult.Invalid("Self-connections on the same node are not allowed.");
        }

        if (Options.EnforcePortDirection && (sourcePort.Type != PortType.Output || targetPort.Type != PortType.Input))
        {
            return ConnectionValidationResult.Invalid("Connections must go from an Output port to an Input port.");
        }

        if (!Options.AllowDuplicateEdges && graph.Edges.Any(e =>
            string.Equals(e.SourceNodeId, args.SourceNodeId, StringComparison.Ordinal) &&
            string.Equals(e.SourcePortId, args.SourcePortId, StringComparison.Ordinal) &&
            string.Equals(e.TargetNodeId, args.TargetNodeId, StringComparison.Ordinal) &&
            string.Equals(e.TargetPortId, args.TargetPortId, StringComparison.Ordinal)))
        {
            return ConnectionValidationResult.Invalid("An identical connection already exists between these ports.");
        }

        if (Options.EnforceDataTypes && !AreTypesCompatible(sourcePort, targetPort))
        {
            return ConnectionValidationResult.Invalid(
                $"Incompatible port types: '{sourcePort.DataType}' cannot connect to '{targetPort.DataType}'.");
        }

        if (Options.EnforceMaxConnections)
        {
            var sourceCount = graph.Edges.Count(e =>
                string.Equals(e.SourceNodeId, sourceNode.Id, StringComparison.Ordinal) &&
                string.Equals(e.SourcePortId, sourcePort.Id, StringComparison.Ordinal));

            if (sourceCount >= sourcePort.MaxConnections)
            {
                return ConnectionValidationResult.Invalid(
                    $"Source port '{sourcePort.Id}' reached its maximum of {sourcePort.MaxConnections} connection(s).");
            }

            var targetCount = graph.Edges.Count(e =>
                string.Equals(e.TargetNodeId, targetNode.Id, StringComparison.Ordinal) &&
                string.Equals(e.TargetPortId, targetPort.Id, StringComparison.Ordinal));

            if (targetCount >= targetPort.MaxConnections)
            {
                return ConnectionValidationResult.Invalid(
                    $"Target port '{targetPort.Id}' reached its maximum of {targetPort.MaxConnections} connection(s).");
            }
        }

        if (Options.PreventCycles && TopologicalSorter.WouldCreateCycle(graph, sourceNode.Id, targetNode.Id))
        {
            return ConnectionValidationResult.Invalid("Connection rejected: creating this edge would introduce a cycle (DAG violation).");
        }

        if (Options.CustomValidator is not null)
        {
            var customResult = Options.CustomValidator(graph, args);
            if (!customResult.IsValid)
            {
                return customResult;
            }
        }

        return ConnectionValidationResult.Valid;
    }

    private bool AreTypesCompatible(PortModel source, PortModel target)
    {
        if (Options.DataTypeMatcher is not null)
        {
            return Options.DataTypeMatcher(source, target);
        }

        if (string.Equals(source.DataType, "any", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(target.DataType, "any", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(source.DataType, "*", StringComparison.Ordinal) ||
            string.Equals(target.DataType, "*", StringComparison.Ordinal))
        {
            return true;
        }

        return string.Equals(source.DataType, target.DataType, StringComparison.OrdinalIgnoreCase);
    }
}
