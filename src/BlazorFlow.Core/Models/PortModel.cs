namespace BlazorFlow.Core.Models;

public class PortModel
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string NodeId { get; set; } = string.Empty;
    public PortType Type { get; init; }
    public PortAlignment Alignment { get; init; } = PortAlignment.Right;
    public string DataType { get; init; } = "default";
    public int MaxConnections { get; init; } = int.MaxValue;
    public string? Label { get; set; }
}
