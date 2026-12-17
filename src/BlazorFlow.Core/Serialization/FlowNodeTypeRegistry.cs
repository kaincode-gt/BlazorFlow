using System.Text.Json;
using System.Text.Json.Nodes;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Core.Serialization;

/// <summary>
/// Controls how <see cref="FlowGraphSerializer"/> handles nodes whose <see cref="NodeModel.Type"/>
/// discriminator is not registered in <see cref="FlowNodeTypeRegistry"/>.
/// </summary>
public enum UnknownNodeTypeHandling
{
    /// <summary>
    /// Preserves raw JSON payload inside <see cref="NodeModel{TData}"/> with <see cref="JsonElement"/>
    /// (or plain <see cref="NodeModel"/> when data is absent) so round-trip serialization is lossless.
    /// </summary>
    PreserveAsJsonElement,

    /// <summary>
    /// Deserializes unregistered node types as plain <see cref="NodeModel"/> without payload data.
    /// </summary>
    FallbackToBaseNode,

    /// <summary>
    /// Throws a <see cref="JsonException"/> when encountering an unregistered node type discriminator.
    /// </summary>
    Throw
}

/// <summary>
/// Describes how a specific <see cref="NodeModel.Type"/> discriminator maps to a strongly-typed
/// <see cref="NodeModel"/> or <see cref="NodeModel{TData}"/> during JSON serialization and deserialization.
/// </summary>
public sealed class FlowNodeTypeRegistration
{
    public string NodeType { get; }
    public Type? DataType { get; }
    public Type ModelType { get; }
    internal Func<NodeModel, JsonSerializerOptions, JsonElement?> SerializeData { get; }
    internal Func<FlowNodeDocument, JsonSerializerOptions, NodeModel> DeserializeNode { get; }

    internal FlowNodeTypeRegistration(
        string nodeType,
        Type modelType,
        Type? dataType,
        Func<NodeModel, JsonSerializerOptions, JsonElement?> serializeData,
        Func<FlowNodeDocument, JsonSerializerOptions, NodeModel> deserializeNode)
    {
        NodeType = nodeType;
        ModelType = modelType;
        DataType = dataType;
        SerializeData = serializeData;
        DeserializeNode = deserializeNode;
    }
}

/// <summary>
/// Extensible registry mapping <see cref="NodeModel.Type"/> discriminator strings to concrete
/// <see cref="NodeModel{TData}"/> payload types or custom <see cref="NodeModel"/> subclasses.
/// </summary>
public sealed class FlowNodeTypeRegistry
{
    private static readonly HashSet<string> BaseNodePropertyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(NodeModel.Id),
        nameof(NodeModel.Type),
        nameof(NodeModel.X),
        nameof(NodeModel.Y),
        nameof(NodeModel.Width),
        nameof(NodeModel.Height),
        nameof(NodeModel.IsSelected),
        nameof(NodeModel.IsDragging),
        nameof(NodeModel.ExecutionState),
        nameof(NodeModel.ExecutionProgress),
        nameof(NodeModel.ExecutionMessage),
        nameof(NodeModel.RenderVersion),
        nameof(NodeModel.Ports),
        nameof(NodeModel.UntypedData)
    };

    private readonly Dictionary<string, FlowNodeTypeRegistration> _registrations = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> RegisteredTypes => _registrations.Keys;

    /// <summary>
    /// Registers a <see cref="NodeModel{TData}"/> payload type for the specified <paramref name="nodeType"/> discriminator.
    /// </summary>
    public FlowNodeTypeRegistry RegisterDataType<TData>(string nodeType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeType);

        var registration = new FlowNodeTypeRegistration(
            nodeType,
            typeof(NodeModel<TData>),
            typeof(TData),
            serializeData: (node, jsonOptions) =>
            {
                var payload = node is NodeModel<TData> typed ? typed.Data : node.UntypedData;
                if (payload is null)
                {
                    return null;
                }

                if (payload is JsonElement rawElement)
                {
                    return rawElement.Clone();
                }

                return JsonSerializer.SerializeToElement(payload, typeof(TData), jsonOptions);
            },
            deserializeNode: (doc, jsonOptions) =>
            {
                TData data = default!;
                if (doc.Data.HasValue &&
                    doc.Data.Value.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
                {
                    data = doc.Data.Value.Deserialize<TData>(jsonOptions)!;
                }

                return new NodeModel<TData>
                {
                    Id = doc.Id,
                    Type = doc.Type,
                    X = doc.X,
                    Y = doc.Y,
                    Width = doc.Width,
                    Height = doc.Height,
                    Ports = BuildPorts(doc),
                    Data = data
                };
            });

        _registrations[nodeType] = registration;
        return this;
    }

    /// <summary>
    /// Registers a <see cref="NodeModel{TData}"/> payload type dynamically for the specified <paramref name="nodeType"/> discriminator.
    /// </summary>
    public FlowNodeTypeRegistry RegisterDataType(string nodeType, Type dataType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeType);
        ArgumentNullException.ThrowIfNull(dataType);

        var method = typeof(FlowNodeTypeRegistry)
            .GetMethod(nameof(RegisterDataType), 1, [typeof(string)])!
            .MakeGenericMethod(dataType);

        method.Invoke(this, [nodeType]);
        return this;
    }

    /// <summary>
    /// Registers a custom <see cref="NodeModel"/> subclass for the specified <paramref name="nodeType"/> discriminator.
    /// When custom delegates are omitted, subclass-specific properties are serialized into and restored from the JSON <c>data</c> object automatically.
    /// </summary>
    public FlowNodeTypeRegistry RegisterNodeType<TNode>(
        string nodeType,
        Func<FlowNodeDocument, JsonSerializerOptions, TNode>? deserializer = null,
        Func<TNode, JsonSerializerOptions, JsonElement?>? serializer = null)
        where TNode : NodeModel
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeType);

        var registration = new FlowNodeTypeRegistration(
            nodeType,
            typeof(TNode),
            dataType: null,
            serializeData: (node, jsonOptions) =>
            {
                if (node is not TNode typedNode)
                {
                    return node.UntypedData is null
                        ? null
                        : JsonSerializer.SerializeToElement(node.UntypedData, node.UntypedData.GetType(), jsonOptions);
                }

                if (serializer is not null)
                {
                    return serializer(typedNode, jsonOptions);
                }

                var serialized = JsonSerializer.SerializeToNode(typedNode, typeof(TNode), jsonOptions) as JsonObject;
                if (serialized is null)
                {
                    return null;
                }

                foreach (var key in serialized.Select(kvp => kvp.Key).ToArray())
                {
                    if (BaseNodePropertyNames.Contains(key))
                    {
                        serialized.Remove(key);
                    }
                }

                return serialized.Count == 0
                    ? null
                    : JsonSerializer.SerializeToElement(serialized, jsonOptions);
            },
            deserializeNode: (doc, jsonOptions) =>
            {
                if (deserializer is not null)
                {
                    var customNode = deserializer(doc, jsonOptions)
                        ?? throw new JsonException($"Custom deserializer for node type '{nodeType}' returned null.");
                    EnsurePortNodeIds(customNode);
                    return customNode;
                }

                var merged = new JsonObject();
                if (doc.Data.HasValue && doc.Data.Value.ValueKind == JsonValueKind.Object)
                {
                    var dataObj = JsonNode.Parse(doc.Data.Value.GetRawText()) as JsonObject;
                    if (dataObj is not null)
                    {
                        foreach (var kvp in dataObj)
                        {
                            merged[kvp.Key] = kvp.Value?.DeepClone();
                        }
                    }
                }

                merged["id"] = doc.Id;
                merged["type"] = doc.Type;
                merged["x"] = doc.X;
                merged["y"] = doc.Y;
                merged["width"] = doc.Width;
                merged["height"] = doc.Height;
                merged["ports"] = JsonSerializer.SerializeToNode(BuildPorts(doc), jsonOptions);

                var node = merged.Deserialize<TNode>(jsonOptions)
                    ?? throw new JsonException($"Could not deserialize node '{doc.Id}' as '{typeof(TNode).Name}'.");
                EnsurePortNodeIds(node);
                return node;
            });

        _registrations[nodeType] = registration;
        return this;
    }

    public bool Unregister(string nodeType)
        => !string.IsNullOrEmpty(nodeType) && _registrations.Remove(nodeType);

    public bool IsRegistered(string nodeType)
        => !string.IsNullOrEmpty(nodeType) && _registrations.ContainsKey(nodeType);

    public bool TryGetRegistration(string nodeType, out FlowNodeTypeRegistration? registration)
    {
        if (string.IsNullOrEmpty(nodeType))
        {
            registration = null;
            return false;
        }

        return _registrations.TryGetValue(nodeType, out registration);
    }

    internal static List<PortModel> BuildPorts(FlowNodeDocument doc)
    {
        var ports = new List<PortModel>(doc.Ports.Count);
        foreach (var portDoc in doc.Ports)
        {
            if (string.IsNullOrWhiteSpace(portDoc.Id))
            {
                throw new JsonException($"Node '{doc.Id}' contains a port with a missing or empty 'id'.");
            }

            ports.Add(new PortModel
            {
                Id = portDoc.Id,
                NodeId = doc.Id,
                Type = portDoc.Type,
                Alignment = portDoc.Alignment,
                DataType = string.IsNullOrWhiteSpace(portDoc.DataType) ? "default" : portDoc.DataType,
                MaxConnections = portDoc.MaxConnections > 0 ? portDoc.MaxConnections : int.MaxValue,
                Label = portDoc.Label
            });
        }

        return ports;
    }

    private static void EnsurePortNodeIds(NodeModel node)
    {
        foreach (var port in node.Ports)
        {
            port.NodeId = node.Id;
        }
    }
}
