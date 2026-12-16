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

public sealed record SnapOptionsDto(
    bool Enabled,
    double GridSize);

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

public sealed record NodeResizedArgs(string Id, double Width, double Height);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ViewportDto))]
[JsonSerializable(typeof(BackgroundOptionsDto))]
[JsonSerializable(typeof(SnapOptionsDto))]
[JsonSerializable(typeof(NodeSnapshotDto))]
[JsonSerializable(typeof(EdgeSnapshotDto))]
[JsonSerializable(typeof(GraphBatchDto))]
[JsonSerializable(typeof(NodeMovedArgs))]
[JsonSerializable(typeof(List<NodeMovedArgs>))]
[JsonSerializable(typeof(NodeResizedArgs))]
[JsonSerializable(typeof(List<NodeResizedArgs>))]
[JsonSerializable(typeof(List<string>))]
public partial class BlazorFlowJsonContext : JsonSerializerContext
{
}
