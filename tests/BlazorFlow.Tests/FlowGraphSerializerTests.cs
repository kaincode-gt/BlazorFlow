using System.Text.Json;
using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;

namespace BlazorFlow.Tests;

public class FlowGraphSerializerTests
{
    private sealed record NumberNodeData(double Value, double Min, double Max);
    private sealed record ColorNodeData(string Hex, double Alpha);

    private sealed class CustomFilterNode : NodeModel
    {
        public string FilterName { get; set; } = "GaussianBlur";
        public int Radius { get; set; } = 4;
    }

    [Fact]
    public void RoundTrip_PolymorphicHeterogeneousGraph_PreservesNodesPortsEdgesViewportAndMetadata()
    {
        var graph = new FlowGraph();
        graph.SetViewport(new ViewportState(125.5, -42.0, 1.35));

        var numNode = new NodeModel<NumberNodeData>
        {
            Id = "num-1",
            Type = "input.number",
            X = 10,
            Y = 20,
            Width = 180,
            Height = 84,
            IsSelected = true,
            ExecutionState = NodeExecutionState.Running,
            ExecutionProgress = 0.5,
            Data = new NumberNodeData(42.5, 0, 100)
        };
        var numOut = numNode.AddPort(PortType.Output, PortAlignment.Right, "number", maxConnections: 4, label: "Value");

        var colorNode = new NodeModel<ColorNodeData>
        {
            Id = "col-1",
            Type = "input.color",
            X = 320,
            Y = 48,
            Width = 220,
            Height = 140,
            Data = new ColorNodeData("#38bdf8", 0.85)
        };
        var colorIn = colorNode.AddPort(PortType.Input, PortAlignment.Left, "number", maxConnections: 1, label: "Alpha");
        var colorOut = colorNode.AddPort(PortType.Output, PortAlignment.Right, "color", label: "RGBA");

        var plainNode = new NodeModel
        {
            Id = "plain-1",
            Type = "note",
            X = 600,
            Y = 120
        };
        var plainIn = plainNode.AddPort(PortType.Input, PortAlignment.Top, "any", label: "In");

        graph.AddNode(numNode);
        graph.AddNode(colorNode);
        graph.AddNode(plainNode);

        graph.AddEdge(new EdgeModel
        {
            Id = "e1",
            SourceNodeId = numNode.Id,
            SourcePortId = numOut.Id,
            TargetNodeId = colorNode.Id,
            TargetPortId = colorIn.Id,
            Type = EdgeType.SmoothStep,
            Animated = true,
            IsSelected = true,
            Label = "alpha"
        });
        graph.AddEdge(new EdgeModel
        {
            Id = "e2",
            SourceNodeId = colorNode.Id,
            SourcePortId = colorOut.Id,
            TargetNodeId = plainNode.Id,
            TargetPortId = plainIn.Id,
            Type = EdgeType.Straight,
            Animated = false
        });

        var options = new FlowGraphSerializerOptions();
        options.NodeTypes
            .RegisterDataType<NumberNodeData>("input.number")
            .RegisterDataType<ColorNodeData>("input.color");

        var serializer = new FlowGraphSerializer(options);
        var metadata = new Dictionary<string, JsonElement>
        {
            ["name"] = JsonSerializer.SerializeToElement("Color Pipeline")
        };

        var json = serializer.Serialize(graph, metadata);
        var doc = serializer.DeserializeDocument(json);
        var restored = serializer.FromDocument(doc);

        Assert.Equal(FlowGraphSerializer.CurrentSchemaVersion, doc.SchemaVersion);
        Assert.NotNull(doc.Metadata);
        Assert.Equal("Color Pipeline", doc.Metadata!["name"].GetString());

        Assert.Equal(new ViewportState(125.5, -42.0, 1.35), restored.Viewport);
        Assert.Equal(3, restored.Nodes.Count);
        Assert.Equal(2, restored.Edges.Count);

        var restoredNum = Assert.IsType<NodeModel<NumberNodeData>>(restored.Nodes[0]);
        Assert.Equal("num-1", restoredNum.Id);
        Assert.Equal("input.number", restoredNum.Type);
        Assert.Equal(42.5, restoredNum.Data.Value);
        Assert.Equal(0, restoredNum.Data.Min);
        Assert.Equal(100, restoredNum.Data.Max);
        // Ephemeral visual state must NOT persist
        Assert.False(restoredNum.IsSelected);
        Assert.Equal(NodeExecutionState.Idle, restoredNum.ExecutionState);
        Assert.Null(restoredNum.ExecutionProgress);
        Assert.Single(restoredNum.Ports);
        Assert.Equal("num-1", restoredNum.Ports[0].NodeId);
        Assert.Equal(4, restoredNum.Ports[0].MaxConnections);
        Assert.Equal("Value", restoredNum.Ports[0].Label);

        var restoredColor = Assert.IsType<NodeModel<ColorNodeData>>(restored.Nodes[1]);
        Assert.Equal("#38bdf8", restoredColor.Data.Hex);
        Assert.Equal(0.85, restoredColor.Data.Alpha);

        var restoredPlain = Assert.IsType<NodeModel>(restored.Nodes[2]);
        Assert.Equal("note", restoredPlain.Type);

        var restoredEdge = restored.Edges[0];
        Assert.Equal("e1", restoredEdge.Id);
        Assert.Equal(EdgeType.SmoothStep, restoredEdge.Type);
        Assert.True(restoredEdge.Animated);
        Assert.False(restoredEdge.IsSelected);
        Assert.Equal("alpha", restoredEdge.Label);
    }

    [Fact]
    public void CustomNodeModelSubclass_RoundTripsAutomaticallyAndWithCustomDelegates()
    {
        var graph = new FlowGraph();
        var autoNode = new CustomFilterNode
        {
            Id = "fx-1",
            Type = "fx.auto",
            X = 50,
            Y = 75,
            FilterName = "Bloom",
            Radius = 12
        };
        autoNode.AddPort(PortType.Input, PortAlignment.Left, "image", label: "Src");

        var delegateNode = new CustomFilterNode
        {
            Id = "fx-2",
            Type = "fx.custom",
            X = 250,
            Y = 75,
            FilterName = "Sharpen",
            Radius = 3
        };
        delegateNode.AddPort(PortType.Output, PortAlignment.Right, "image", label: "Out");

        graph.AddNode(autoNode);
        graph.AddNode(delegateNode);

        var options = new FlowGraphSerializerOptions();
        options.NodeTypes
            .RegisterNodeType<CustomFilterNode>("fx.auto")
            .RegisterNodeType<CustomFilterNode>(
                "fx.custom",
                deserializer: (doc, _) => new CustomFilterNode
                {
                    Id = doc.Id,
                    Type = doc.Type,
                    X = doc.X,
                    Y = doc.Y,
                    Width = doc.Width,
                    Height = doc.Height,
                    FilterName = doc.Data!.Value.GetProperty("filter").GetString()!,
                    Radius = doc.Data!.Value.GetProperty("r").GetInt32(),
                    Ports = doc.Ports.Select(p => new PortModel
                    {
                        Id = p.Id,
                        Type = p.Type,
                        Alignment = p.Alignment,
                        DataType = p.DataType,
                        MaxConnections = p.MaxConnections,
                        Label = p.Label
                    }).ToList()
                },
                serializer: (node, _) => JsonSerializer.SerializeToElement(new { filter = node.FilterName, r = node.Radius }));

        var serializer = new FlowGraphSerializer(options);
        var json = serializer.Serialize(graph);
        var restored = serializer.Deserialize(json);

        var restoredAuto = Assert.IsType<CustomFilterNode>(restored.Nodes[0]);
        Assert.Equal("Bloom", restoredAuto.FilterName);
        Assert.Equal(12, restoredAuto.Radius);
        Assert.Single(restoredAuto.Ports);
        Assert.Equal("fx-1", restoredAuto.Ports[0].NodeId);

        var restoredCustom = Assert.IsType<CustomFilterNode>(restored.Nodes[1]);
        Assert.Equal("Sharpen", restoredCustom.FilterName);
        Assert.Equal(3, restoredCustom.Radius);
        Assert.Single(restoredCustom.Ports);
        Assert.Equal("fx-2", restoredCustom.Ports[0].NodeId);
    }

    [Fact]
    public void UnknownNodeHandling_PreserveFallbackAndThrowBehaveAsConfigured()
    {
        var graph = new FlowGraph();
        graph.AddNode(new NodeModel<NumberNodeData>
        {
            Id = "n1",
            Type = "plugin.unknown",
            Data = new NumberNodeData(7.5, 0, 10)
        });

        var writer = new FlowGraphSerializer();
        var json = writer.Serialize(graph);

        // 1. PreserveAsJsonElement (default): lossless round-trip even without registration
        var preserveSerializer = new FlowGraphSerializer(new FlowGraphSerializerOptions
        {
            UnknownNodeHandling = UnknownNodeTypeHandling.PreserveAsJsonElement
        });
        var preservedGraph = preserveSerializer.Deserialize(json);
        var preservedNode = Assert.IsType<NodeModel<JsonElement>>(preservedGraph.Nodes[0]);
        Assert.Equal(7.5, preservedNode.Data.GetProperty("value").GetDouble());

        var reserialized = preserveSerializer.Serialize(preservedGraph);
        var typedOptions = new FlowGraphSerializerOptions();
        typedOptions.NodeTypes.RegisterDataType<NumberNodeData>("plugin.unknown");
        var typedGraph = new FlowGraphSerializer(typedOptions).Deserialize(reserialized);
        var typedNode = Assert.IsType<NodeModel<NumberNodeData>>(typedGraph.Nodes[0]);
        Assert.Equal(7.5, typedNode.Data.Value);

        // 2. FallbackToBaseNode
        var fallbackSerializer = new FlowGraphSerializer(new FlowGraphSerializerOptions
        {
            UnknownNodeHandling = UnknownNodeTypeHandling.FallbackToBaseNode
        });
        var fallbackGraph = fallbackSerializer.Deserialize(json);
        Assert.Equal(typeof(NodeModel), fallbackGraph.Nodes[0].GetType());

        // 3. Throw
        var strictSerializer = new FlowGraphSerializer(new FlowGraphSerializerOptions
        {
            UnknownNodeHandling = UnknownNodeTypeHandling.Throw
        });
        Assert.Throws<JsonException>(() => strictSerializer.Deserialize(json));
    }

    [Fact]
    public void ImportJson_IsAtomicOnFailureAndCoalescesOnSuccess()
    {
        var controller = new FlowController();
        controller.AddNode(new NodeModel<NumberNodeData>
        {
            Id = "existing",
            Type = "input.number",
            Data = new NumberNodeData(1, 0, 10)
        }, recordHistory: true);

        var options = new FlowGraphSerializerOptions();
        options.NodeTypes.RegisterDataType<NumberNodeData>("input.number");
        var serializer = new FlowGraphSerializer(options);

        // Invalid JSON or unsupported schema must NOT touch existing graph
        Assert.Throws<JsonException>(() => controller.ImportJson("{ invalid json", serializer));
        Assert.Throws<JsonException>(() => controller.ImportJson("""{"schemaVersion":99,"nodes":[],"edges":[]}""", serializer));
        Assert.Single(controller.Graph.Nodes);
        Assert.Equal("existing", controller.Graph.Nodes[0].Id);
        Assert.True(controller.CanUndo);

        // Valid import replaces graph in a single GraphChanged batch and clears history
        var exported = controller.ExportJson(serializer);
        var graphChangedCount = 0;
        controller.GraphChanged += () => graphChangedCount++;

        controller.ImportJson(exported, serializer, clearHistory: true);

        Assert.Equal(1, graphChangedCount);
        Assert.False(controller.CanUndo);
        var imported = Assert.IsType<NodeModel<NumberNodeData>>(controller.Graph.Nodes[0]);
        Assert.Equal(1, imported.Data.Value);
    }
}
