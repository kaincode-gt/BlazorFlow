namespace BlazorFlow.Core.Models;

/// <summary>
/// Non-generic base node model enabling heterogeneous node collections in the same graph.
/// </summary>
public class NodeModel
{
    private double? _executionProgress;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Type { get; init; } = "default";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 200;
    public double Height { get; set; } = 100;
    public bool IsSelected { get; set; }
    public bool IsDragging { get; set; }
    public NodeExecutionState ExecutionState { get; set; } = NodeExecutionState.Idle;

    /// <summary>
    /// Optional normalized execution progress in the range [0.0, 1.0]. Values outside this range are clamped;
    /// non-finite values reset progress to <c>null</c>.
    /// </summary>
    public double? ExecutionProgress
    {
        get => _executionProgress;
        set => _executionProgress = value.HasValue && double.IsFinite(value.Value)
            ? Math.Clamp(value.Value, 0.0, 1.0)
            : null;
    }

    /// <summary>
    /// Optional short status or error message associated with the current <see cref="ExecutionState"/>.
    /// </summary>
    public string? ExecutionMessage { get; set; }

    public long RenderVersion { get; private set; }
    public List<PortModel> Ports { get; init; } = [];

    public virtual object? UntypedData => null;

    /// <summary>
    /// Increments <see cref="RenderVersion"/> so a memoized node wrapper re-renders on the next pass.
    /// </summary>
    public void MarkDirty() => RenderVersion++;

    public PortModel AddPort(PortType type, PortAlignment alignment, string dataType = "default", int maxConnections = int.MaxValue, string? label = null)
    {
        var port = new PortModel
        {
            NodeId = Id,
            Type = type,
            Alignment = alignment,
            DataType = dataType,
            MaxConnections = maxConnections,
            Label = label
        };
        Ports.Add(port);
        return port;
    }
}

/// <summary>
/// Strongly-typed node model carrying domain-specific payload data.
/// </summary>
public class NodeModel<TData> : NodeModel
{
    public TData Data { get; set; } = default!;

    public override object? UntypedData => Data;
}
