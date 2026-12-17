using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Execution;

/// <summary>
/// Non-generic execution contract for a node type. Receives resolved input values by port ID
/// and returns output values keyed by output port ID.
/// </summary>
public interface INodeExecutor
{
    ValueTask<NodeExecutionResult> ExecuteAsync(NodeExecutionContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Strongly-typed execution contract for a <see cref="NodeModel{TData}"/> node.
/// </summary>
public interface INodeExecutor<TData> : INodeExecutor
{
    ValueTask<NodeExecutionResult> ExecuteAsync(
        NodeModel<TData> node,
        NodeExecutionContext context,
        CancellationToken cancellationToken);

    ValueTask<NodeExecutionResult> INodeExecutor.ExecuteAsync(
        NodeExecutionContext context,
        CancellationToken cancellationToken)
    {
        if (context.Node is not NodeModel<TData> typed)
        {
            throw new InvalidOperationException(
                $"Executor '{GetType().Name}' expects NodeModel<{typeof(TData).Name}> for node '{context.Node.Id}' (type '{context.Node.Type}'), but received '{context.Node.GetType().Name}'.");
        }

        return ExecuteAsync(typed, context, cancellationToken);
    }
}

/// <summary>
/// Resolved upstream input values for a node execution, indexed by target <see cref="PortModel.Id"/>.
/// Supports both single-connection and fan-in (multi-connection) ports.
/// </summary>
public sealed class NodeExecutionInputs
{
    public static NodeExecutionInputs Empty { get; } = new(new Dictionary<string, IReadOnlyList<object?>>(StringComparer.Ordinal));

    private readonly IReadOnlyDictionary<string, IReadOnlyList<object?>> _valuesByPortId;

    public NodeExecutionInputs(IReadOnlyDictionary<string, IReadOnlyList<object?>> valuesByPortId)
    {
        _valuesByPortId = valuesByPortId;
    }

    public IReadOnlyCollection<string> PortIds => _valuesByPortId.Keys as IReadOnlyCollection<string>
        ?? _valuesByPortId.Keys.ToArray();

    public bool HasValue(string portId)
        => !string.IsNullOrEmpty(portId) &&
           _valuesByPortId.TryGetValue(portId, out var list) &&
           list.Count > 0;

    public bool TryGetValue(string portId, out object? value)
    {
        if (!string.IsNullOrEmpty(portId) &&
            _valuesByPortId.TryGetValue(portId, out var list) &&
            list.Count > 0)
        {
            value = list[0];
            return true;
        }

        value = null;
        return false;
    }

    public bool TryGetValue<T>(string portId, out T? value)
    {
        if (TryGetValue(portId, out var raw))
        {
            if (raw is T typed)
            {
                value = typed;
                return true;
            }

            if (raw is null && default(T) is null)
            {
                value = default;
                return true;
            }
        }

        value = default;
        return false;
    }

    public T GetValue<T>(string portId, T defaultValue = default!)
        => TryGetValue<T>(portId, out var value) ? value! : defaultValue;

    public IReadOnlyList<object?> GetValues(string portId)
        => !string.IsNullOrEmpty(portId) && _valuesByPortId.TryGetValue(portId, out var list)
            ? list
            : Array.Empty<object?>();

    public IReadOnlyList<T> GetValues<T>(string portId)
    {
        var raw = GetValues(portId);
        if (raw.Count == 0)
        {
            return Array.Empty<T>();
        }

        var result = new List<T>(raw.Count);
        foreach (var item in raw)
        {
            if (item is T typed)
            {
                result.Add(typed);
            }
        }
        return result;
    }
}

/// <summary>
/// Output values produced by a node execution, keyed by output <see cref="PortModel.Id"/>.
/// </summary>
public sealed class NodeExecutionResult
{
    public static NodeExecutionResult Empty { get; } = new(
        new Dictionary<string, object?>(StringComparer.Ordinal));

    public IReadOnlyDictionary<string, object?> Outputs { get; }
    public string? Message { get; }

    public NodeExecutionResult(IReadOnlyDictionary<string, object?> outputs, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        Outputs = outputs;
        Message = message;
    }

    public static NodeExecutionResult Single(string outputPortId, object? value, string? message = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPortId);
        return new NodeExecutionResult(
            new Dictionary<string, object?>(1, StringComparer.Ordinal)
            {
                [outputPortId] = value
            },
            message);
    }

    public static NodeExecutionResult From(params (string PortId, object? Value)[] outputs)
    {
        var map = new Dictionary<string, object?>(outputs.Length, StringComparer.Ordinal);
        foreach (var (portId, value) in outputs)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(portId);
            map[portId] = value;
        }
        return new NodeExecutionResult(map);
    }
}

/// <summary>
/// Execution context passed to an <see cref="INodeExecutor"/> during a single node run.
/// </summary>
public sealed class NodeExecutionContext
{
    private readonly Action<double, string?> _reportProgress;

    public NodeModel Node { get; }
    public FlowGraph Graph { get; }
    public NodeExecutionInputs Inputs { get; }
    public ExecutionCache Cache { get; }
    public IServiceProvider? Services { get; }
    public IReadOnlyDictionary<string, object?> Properties { get; }

    internal NodeExecutionContext(
        NodeModel node,
        FlowGraph graph,
        NodeExecutionInputs inputs,
        ExecutionCache cache,
        IServiceProvider? services,
        IReadOnlyDictionary<string, object?> properties,
        Action<double, string?> reportProgress)
    {
        Node = node;
        Graph = graph;
        Inputs = inputs;
        Cache = cache;
        Services = services;
        Properties = properties;
        _reportProgress = reportProgress;
    }

    /// <summary>
    /// Reports normalized execution progress in [0.0, 1.0] (clamped automatically) and an optional status message.
    /// </summary>
    public void ReportProgress(double progress, string? message = null)
    {
        var clamped = double.IsFinite(progress) ? Math.Clamp(progress, 0.0, 1.0) : 0.0;
        _reportProgress(clamped, message);
    }

    public bool TryGetInput<T>(string portId, out T? value)
        => Inputs.TryGetValue(portId, out value);

    public T GetInput<T>(string portId, T defaultValue = default!)
        => Inputs.GetValue(portId, defaultValue);

    public bool TryGetInputByLabel<T>(string portLabel, out T? value)
    {
        var port = FindPortByLabel(PortType.Input, portLabel);
        if (port is not null)
        {
            return Inputs.TryGetValue(port.Id, out value);
        }

        value = default;
        return false;
    }

    public T GetInputByLabel<T>(string portLabel, T defaultValue = default!)
        => TryGetInputByLabel<T>(portLabel, out var value) ? value! : defaultValue;

    public IReadOnlyList<T> GetInputsByLabel<T>(string portLabel)
    {
        var port = FindPortByLabel(PortType.Input, portLabel);
        return port is not null ? Inputs.GetValues<T>(port.Id) : Array.Empty<T>();
    }

    /// <summary>
    /// Builds a single-output <see cref="NodeExecutionResult"/> using an output port's <see cref="PortModel.Id"/>.
    /// </summary>
    public NodeExecutionResult Output(string outputPortId, object? value, string? message = null)
        => NodeExecutionResult.Single(outputPortId, value, message);

    /// <summary>
    /// Builds a single-output <see cref="NodeExecutionResult"/> by matching the node's output port <see cref="PortModel.Label"/>.
    /// </summary>
    public NodeExecutionResult OutputByLabel(string outputPortLabel, object? value, string? message = null)
    {
        var port = FindPortByLabel(PortType.Output, outputPortLabel)
            ?? throw new InvalidOperationException(
                $"Node '{Node.Id}' (type '{Node.Type}') does not have an output port labeled '{outputPortLabel}'.");

        return NodeExecutionResult.Single(port.Id, value, message);
    }

    /// <summary>
    /// Builds a single-output <see cref="NodeExecutionResult"/> targeting the node's first output port.
    /// </summary>
    public NodeExecutionResult FirstOutput(object? value, string? message = null)
    {
        var port = Node.Ports.FirstOrDefault(p => p.Type == PortType.Output)
            ?? throw new InvalidOperationException(
                $"Node '{Node.Id}' (type '{Node.Type}') has no output ports.");

        return NodeExecutionResult.Single(port.Id, value, message);
    }

    private PortModel? FindPortByLabel(PortType type, string label)
    {
        foreach (var port in Node.Ports)
        {
            if (port.Type == type && string.Equals(port.Label, label, StringComparison.OrdinalIgnoreCase))
            {
                return port;
            }
        }
        return null;
    }
}
