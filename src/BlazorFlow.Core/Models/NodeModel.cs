namespace BlazorFlow.Core.Models;

/// <summary>
/// Non-generic base node model enabling heterogeneous node collections in the same graph.
/// </summary>
public class NodeModel
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Type { get; init; } = "default";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 200;
    public double Height { get; set; } = 100;
    public bool IsSelected { get; set; }
    public bool IsDragging { get; set; }
    public List<PortModel> Ports { get; init; } = [];

    public virtual object? UntypedData => null;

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
