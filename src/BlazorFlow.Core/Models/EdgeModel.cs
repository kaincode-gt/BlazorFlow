namespace BlazorFlow.Core.Models;

public class EdgeModel
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string SourceNodeId { get; init; } = string.Empty;
    public string SourcePortId { get; init; } = string.Empty;
    public string TargetNodeId { get; init; } = string.Empty;
    public string TargetPortId { get; init; } = string.Empty;
    public EdgeType Type { get; set; } = EdgeType.Bezier;
    public bool Animated { get; set; }
    public bool IsSelected { get; set; }
    public string? Label { get; set; }
}
