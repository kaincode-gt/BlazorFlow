using System.Text.Json;
using System.Text.Json.Serialization;
using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Core.Serialization;

/// <summary>
/// Configuration options for <see cref="FlowGraphSerializer"/>.
/// </summary>
public sealed class FlowGraphSerializerOptions
{
    public FlowNodeTypeRegistry NodeTypes { get; init; } = new();
    public JsonSerializerOptions JsonOptions { get; init; } = CreateDefaultJsonOptions();
    public UnknownNodeTypeHandling UnknownNodeHandling { get; set; } = UnknownNodeTypeHandling.PreserveAsJsonElement;
    public bool WriteIndented { get; set; } = true;
    public bool IncludeViewport { get; set; } = true;

    public static JsonSerializerOptions CreateDefaultJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = true
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

/// <summary>
/// Extensible JSON serializer and deserializer for complete <see cref="FlowGraph"/> instances,
/// supporting polymorphic node payloads discriminated by <see cref="NodeModel.Type"/>.
/// </summary>
public sealed class FlowGraphSerializer
{
    public const int CurrentSchemaVersion = 1;

    public FlowGraphSerializerOptions Options { get; }

    public FlowGraphSerializer(FlowGraphSerializerOptions? options = null)
    {
        Options = options ?? new FlowGraphSerializerOptions();
    }

    public string Serialize(FlowGraph graph, IReadOnlyDictionary<string, JsonElement>? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var document = ToDocument(graph, metadata);
        return JsonSerializer.Serialize(document, BuildEffectiveJsonOptions());
    }

    public byte[] SerializeToUtf8Bytes(FlowGraph graph, IReadOnlyDictionary<string, JsonElement>? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var document = ToDocument(graph, metadata);
        return JsonSerializer.SerializeToUtf8Bytes(document, BuildEffectiveJsonOptions());
    }

    public FlowGraphDocument ToDocument(FlowGraph graph, IReadOnlyDictionary<string, JsonElement>? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var jsonOptions = BuildEffectiveJsonOptions();

        var nodes = new List<FlowNodeDocument>(graph.Nodes.Count);
        foreach (var node in graph.Nodes)
        {
            JsonElement? dataElement;
            if (Options.NodeTypes.TryGetRegistration(node.Type, out var registration) && registration is not null)
            {
                dataElement = registration.SerializeData(node, jsonOptions);
            }
            else
            {
                dataElement = SerializeUnregisteredData(node, jsonOptions);
            }

            var ports = new List<FlowPortDocument>(node.Ports.Count);
            foreach (var port in node.Ports)
            {
                ports.Add(new FlowPortDocument
                {
                    Id = port.Id,
                    Type = port.Type,
                    Alignment = port.Alignment,
                    DataType = port.DataType,
                    MaxConnections = port.MaxConnections,
                    Label = port.Label
                });
            }

            nodes.Add(new FlowNodeDocument
            {
                Id = node.Id,
                Type = node.Type,
                X = node.X,
                Y = node.Y,
                Width = node.Width,
                Height = node.Height,
                Ports = ports,
                Data = dataElement
            });
        }

        var edges = new List<FlowEdgeDocument>(graph.Edges.Count);
        foreach (var edge in graph.Edges)
        {
            edges.Add(new FlowEdgeDocument
            {
                Id = edge.Id,
                SourceNodeId = edge.SourceNodeId,
                SourcePortId = edge.SourcePortId,
                TargetNodeId = edge.TargetNodeId,
                TargetPortId = edge.TargetPortId,
                Type = edge.Type,
                Animated = edge.Animated,
                Label = edge.Label
            });
        }

        Dictionary<string, JsonElement>? clonedMetadata = null;
        if (metadata is { Count: > 0 })
        {
            clonedMetadata = new Dictionary<string, JsonElement>(metadata.Count, StringComparer.Ordinal);
            foreach (var kvp in metadata)
            {
                clonedMetadata[kvp.Key] = kvp.Value.Clone();
            }
        }

        return new FlowGraphDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            Viewport = Options.IncludeViewport ? ViewportDto.FromState(graph.Viewport) : null,
            Nodes = nodes,
            Edges = edges,
            Metadata = clonedMetadata
        };
    }

    public FlowGraphDocument DeserializeDocument(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var document = JsonSerializer.Deserialize<FlowGraphDocument>(json, BuildEffectiveJsonOptions())
            ?? throw new JsonException("Deserialized FlowGraphDocument was null.");

        ValidateDocument(document);
        return document;
    }

    public FlowGraphDocument DeserializeDocument(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.IsEmpty)
        {
            throw new JsonException("JSON payload is empty.");
        }

        var document = JsonSerializer.Deserialize<FlowGraphDocument>(utf8Json, BuildEffectiveJsonOptions())
            ?? throw new JsonException("Deserialized FlowGraphDocument was null.");

        ValidateDocument(document);
        return document;
    }

    public FlowGraph Deserialize(string json)
        => FromDocument(DeserializeDocument(json));

    public FlowGraph Deserialize(ReadOnlySpan<byte> utf8Json)
        => FromDocument(DeserializeDocument(utf8Json));

    public FlowGraph FromDocument(FlowGraphDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ValidateDocument(document);

        var jsonOptions = BuildEffectiveJsonOptions();
        var graph = new FlowGraph();

        if (document.Viewport is not null)
        {
            graph.SetViewport(document.Viewport.ToState());
        }

        foreach (var nodeDoc in document.Nodes)
        {
            if (string.IsNullOrWhiteSpace(nodeDoc.Id))
            {
                throw new JsonException("Serialized node is missing a required non-empty 'id'.");
            }

            var node = DeserializeNode(nodeDoc, jsonOptions);
            graph.AddNode(node);
        }

        foreach (var edgeDoc in document.Edges)
        {
            if (string.IsNullOrWhiteSpace(edgeDoc.SourceNodeId) ||
                string.IsNullOrWhiteSpace(edgeDoc.SourcePortId) ||
                string.IsNullOrWhiteSpace(edgeDoc.TargetNodeId) ||
                string.IsNullOrWhiteSpace(edgeDoc.TargetPortId))
            {
                throw new JsonException(
                    $"Serialized edge '{edgeDoc.Id}' is missing required source or target node/port identifiers.");
            }

            var edge = new EdgeModel
            {
                Id = string.IsNullOrWhiteSpace(edgeDoc.Id) ? Guid.NewGuid().ToString("N") : edgeDoc.Id,
                SourceNodeId = edgeDoc.SourceNodeId,
                SourcePortId = edgeDoc.SourcePortId,
                TargetNodeId = edgeDoc.TargetNodeId,
                TargetPortId = edgeDoc.TargetPortId,
                Type = edgeDoc.Type,
                Animated = edgeDoc.Animated,
                Label = edgeDoc.Label
            };

            graph.AddEdge(edge);
        }

        return graph;
    }

    /// <summary>
    /// Atomically deserializes <paramref name="json"/> and replaces the contents of <paramref name="controller"/>
    /// inside a single <see cref="FlowController.RunBatch"/> notification.
    /// If deserialization fails, the existing graph in <paramref name="controller"/> remains untouched.
    /// </summary>
    public FlowGraphDocument LoadInto(FlowController controller, string json, bool clearHistory = true)
    {
        ArgumentNullException.ThrowIfNull(controller);
        var document = DeserializeDocument(json);
        LoadInto(controller, document, clearHistory);
        return document;
    }

    /// <summary>
    /// Atomically hydrates <paramref name="document"/> and replaces the contents of <paramref name="controller"/>
    /// inside a single <see cref="FlowController.RunBatch"/> notification.
    /// </summary>
    public void LoadInto(FlowController controller, FlowGraphDocument document, bool clearHistory = true)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(document);

        // Hydrate completely before touching controller so errors never leave a half-loaded graph
        var hydrated = FromDocument(document);

        controller.RunBatch(() =>
        {
            controller.ClearGraph(clearHistory);

            if (document.Viewport is not null)
            {
                controller.SetViewport(hydrated.Viewport);
            }

            foreach (var node in hydrated.Nodes)
            {
                controller.AddNode(node, recordHistory: false);
            }

            foreach (var edge in hydrated.Edges)
            {
                controller.AddEdge(edge, recordHistory: false);
            }
        });
    }

    private NodeModel DeserializeNode(FlowNodeDocument nodeDoc, JsonSerializerOptions jsonOptions)
    {
        if (Options.NodeTypes.TryGetRegistration(nodeDoc.Type, out var registration) && registration is not null)
        {
            return registration.DeserializeNode(nodeDoc, jsonOptions);
        }

        switch (Options.UnknownNodeHandling)
        {
            case UnknownNodeTypeHandling.Throw:
                throw new JsonException(
                    $"Unknown node type '{nodeDoc.Type}' for node '{nodeDoc.Id}'. Register it in FlowNodeTypeRegistry or configure UnknownNodeHandling.");

            case UnknownNodeTypeHandling.PreserveAsJsonElement
                when nodeDoc.Data.HasValue &&
                     nodeDoc.Data.Value.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined:
                return new NodeModel<JsonElement>
                {
                    Id = nodeDoc.Id,
                    Type = nodeDoc.Type,
                    X = nodeDoc.X,
                    Y = nodeDoc.Y,
                    Width = nodeDoc.Width,
                    Height = nodeDoc.Height,
                    Ports = FlowNodeTypeRegistry.BuildPorts(nodeDoc),
                    Data = nodeDoc.Data.Value.Clone()
                };

            default:
                return new NodeModel
                {
                    Id = nodeDoc.Id,
                    Type = nodeDoc.Type,
                    X = nodeDoc.X,
                    Y = nodeDoc.Y,
                    Width = nodeDoc.Width,
                    Height = nodeDoc.Height,
                    Ports = FlowNodeTypeRegistry.BuildPorts(nodeDoc)
                };
        }
    }

    private static JsonElement? SerializeUnregisteredData(NodeModel node, JsonSerializerOptions jsonOptions)
    {
        var payload = node.UntypedData;
        if (payload is null)
        {
            return null;
        }

        if (payload is JsonElement rawElement)
        {
            return rawElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                ? null
                : rawElement.Clone();
        }

        return JsonSerializer.SerializeToElement(payload, payload.GetType(), jsonOptions);
    }

    private static void ValidateDocument(FlowGraphDocument document)
    {
        if (document.SchemaVersion <= 0 || document.SchemaVersion > CurrentSchemaVersion)
        {
            throw new JsonException(
                $"Unsupported BlazorFlow graph schemaVersion '{document.SchemaVersion}'. Supported version: 1..{CurrentSchemaVersion}.");
        }
    }

    private JsonSerializerOptions BuildEffectiveJsonOptions()
    {
        if (Options.JsonOptions.WriteIndented == Options.WriteIndented)
        {
            return Options.JsonOptions;
        }

        return new JsonSerializerOptions(Options.JsonOptions)
        {
            WriteIndented = Options.WriteIndented
        };
    }
}
