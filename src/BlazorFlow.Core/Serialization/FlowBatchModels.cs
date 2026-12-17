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

public sealed record ConnectionOptionsDto(
    bool PreventCycles,
    string DefaultEdgeType);

public sealed record MinimapOptionsDto(
    string NodeColor,
    string SelectedNodeColor,
    string MaskColor,
    string ViewportStrokeColor);

public sealed record VirtualizationOptionsDto(
    bool Enabled,
    double BufferPx,
    double LodZoomThreshold,
    int MaxMountedNodes);

public sealed record VisibilityChangedArgs(
    IReadOnlyList<string> NodeIds,
    bool IsLodActive,
    int TotalNodes);

public sealed record PortSnapshotDto(
    string Id,
    string NodeId,
    string Type,
    string Alignment,
    string DataType,
    int MaxConnections);

public sealed record NodeSnapshotDto(
    string Id,
    double X,
    double Y,
    double Width,
    double Height,
    bool IsSelected,
    IReadOnlyList<PortSnapshotDto> Ports,
    string ExecutionState = "Idle",
    double? ExecutionProgress = null);

public sealed record EdgeSnapshotDto(
    string Id,
    string SourceNodeId,
    string SourcePortId,
    string TargetNodeId,
    string TargetPortId,
    string Type,
    bool Animated,
    bool IsSelected,
    string? Label = null);

public sealed record GraphBatchDto(
    long Version,
    ViewportDto? Viewport,
    IReadOnlyList<NodeSnapshotDto>? Nodes,
    IReadOnlyList<EdgeSnapshotDto>? Edges);

public sealed record NodeMovedArgs(string Id, double NewX, double NewY);

public sealed record NodeResizedArgs(string Id, double Width, double Height);

public sealed record ConnectionArgs(
    string SourceNodeId,
    string SourcePortId,
    string TargetNodeId,
    string TargetPortId);

public sealed record ConnectionRejectedArgs(ConnectionArgs Connection, string Reason);

public sealed record SelectionChangedArgs(
    IReadOnlyList<string> NodeIds,
    IReadOnlyList<string> EdgeIds);

public sealed record DeleteSelectionArgs(
    IReadOnlyList<string> NodeIds,
    IReadOnlyList<string> EdgeIds);

public sealed record NodeExecutionStateChangedArgs(
    string NodeId,
    NodeExecutionState PreviousState,
    NodeExecutionState State,
    double? Progress,
    string? Message = null);

public sealed record NodeDataChangedArgs(
    string NodeId,
    string? PropertyName = null,
    long RenderVersion = 0);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ViewportDto))]
[JsonSerializable(typeof(BackgroundOptionsDto))]
[JsonSerializable(typeof(SnapOptionsDto))]
[JsonSerializable(typeof(ConnectionOptionsDto))]
[JsonSerializable(typeof(MinimapOptionsDto))]
[JsonSerializable(typeof(VirtualizationOptionsDto))]
[JsonSerializable(typeof(VisibilityChangedArgs))]
[JsonSerializable(typeof(PortSnapshotDto))]
[JsonSerializable(typeof(NodeSnapshotDto))]
[JsonSerializable(typeof(EdgeSnapshotDto))]
[JsonSerializable(typeof(GraphBatchDto))]
[JsonSerializable(typeof(NodeMovedArgs))]
[JsonSerializable(typeof(List<NodeMovedArgs>))]
[JsonSerializable(typeof(NodeResizedArgs))]
[JsonSerializable(typeof(List<NodeResizedArgs>))]
[JsonSerializable(typeof(ConnectionArgs))]
[JsonSerializable(typeof(SelectionChangedArgs))]
[JsonSerializable(typeof(DeleteSelectionArgs))]
[JsonSerializable(typeof(NodeExecutionStateChangedArgs))]
[JsonSerializable(typeof(NodeDataChangedArgs))]
[JsonSerializable(typeof(List<string>))]
public partial class BlazorFlowJsonContext : JsonSerializerContext
{
}
