using System.Text.Json.Serialization;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Core.Serialization;

public sealed record ViewportDto(double X, double Y, double Zoom)
{
    public static ViewportDto FromState(ViewportState state) => new(state.X, state.Y, state.Zoom);
    public ViewportState ToState() => new(X, Y, Zoom);
}

public sealed record BackgroundOptionsDto(
    string Variant,
    double Gap,
    string Color,
    bool ShowOrigin = true);

public sealed record NodeSnapshotDto(
    string Id,
    double X,
    double Y,
    double Width,
    double Height,
    bool IsSelected);

public sealed record EdgeSnapshotDto(
    string Id,
    string SourceNodeId,
    string SourcePortId,
    string TargetNodeId,
    string TargetPortId,
    string Type,
    bool Animated,
    bool IsSelected);

public sealed record GraphBatchDto(
    long Version,
    ViewportDto? Viewport,
    IReadOnlyList<NodeSnapshotDto>? Nodes,
    IReadOnlyList<EdgeSnapshotDto>? Edges);

public sealed record NodeMovedArgs(string Id, double NewX, double NewY);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ViewportDto))]
[JsonSerializable(typeof(BackgroundOptionsDto))]
[JsonSerializable(typeof(NodeSnapshotDto))]
[JsonSerializable(typeof(EdgeSnapshotDto))]
[JsonSerializable(typeof(GraphBatchDto))]
[JsonSerializable(typeof(NodeMovedArgs))]
[JsonSerializable(typeof(List<NodeMovedArgs>))]
public partial class BlazorFlowJsonContext : JsonSerializerContext
{
}
