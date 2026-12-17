using System.Text.Json;
using System.Text.Json.Serialization;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Core.Serialization;

/// <summary>
/// Versioned JSON document representation of a complete <see cref="Graph.FlowGraph"/>.
/// Ephemeral visual state (selection, dragging, execution state) is intentionally excluded.
/// </summary>
public sealed class FlowGraphDocument
{
    public int SchemaVersion { get; init; } = FlowGraphSerializer.CurrentSchemaVersion;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ViewportDto? Viewport { get; init; }

    public List<FlowNodeDocument> Nodes { get; init; } = [];

    public List<FlowEdgeDocument> Edges { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, JsonElement>? Metadata { get; init; }
}

/// <summary>
/// Serializable representation of a node with a polymorphic <see cref="Type"/> discriminator
/// and an extensible JSON payload in <see cref="Data"/>.
/// </summary>
public sealed class FlowNodeDocument
{
    public string Id { get; init; } = string.Empty;
    public string Type { get; init; } = "default";
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; } = 200;
    public double Height { get; init; } = 100;
    public List<FlowPortDocument> Ports { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Data { get; init; }
}

/// <summary>
/// Serializable representation of a <see cref="PortModel"/>.
/// </summary>
public sealed class FlowPortDocument
{
    public string Id { get; init; } = string.Empty;
    public PortType Type { get; init; }
    public PortAlignment Alignment { get; init; } = PortAlignment.Right;
    public string DataType { get; init; } = "default";
    public int MaxConnections { get; init; } = int.MaxValue;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }
}

/// <summary>
/// Serializable representation of an <see cref="EdgeModel"/>.
/// </summary>
public sealed class FlowEdgeDocument
{
    public string Id { get; init; } = string.Empty;
    public string SourceNodeId { get; init; } = string.Empty;
    public string SourcePortId { get; init; } = string.Empty;
    public string TargetNodeId { get; init; } = string.Empty;
    public string TargetPortId { get; init; } = string.Empty;
    public EdgeType Type { get; init; } = EdgeType.Bezier;
    public bool Animated { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }
}
