using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;
using BlazorFlow.Execution;
using BlazorFlow.Studio;
using BlazorFlow.Studio.Inspector;
using BlazorFlow.Studio.Models;
using BlazorFlow.Studio.Palette;
using Microsoft.AspNetCore.Components;

namespace BlazorFlow.Tests;

public class StudioKitTests
{
    private sealed class CustomInspectorPayload
    {
        [FlowProperty(DisplayName = "Intensity", Group = "FX", Order = 2, Min = 0, Max = 100, UseSlider = true)]
        public double Intensity { get; set; } = 50;

        [FlowProperty(DisplayName = "Label", Group = "General", Order = 1)]
        public string Label { get; set; } = "Blur";

        [FlowProperty(Hidden = true)]
        public string HiddenSecret { get; set; } = "skip";

        [FlowPropertyIgnore]
        public int InternalCounter { get; set; }
    }

    private sealed class PlainPayload
    {
        public string Name { get; set; } = "A";
        public int Count { get; set; } = 3;
    }

    [Fact]
    public void FlowColor_HexRgbHslAlphaConversions_AreAccurate()
    {
        var sky = FlowColor.ParseHex("#38BDF8");
        Assert.Equal(56, sky.R);
        Assert.Equal(189, sky.G);
        Assert.Equal(248, sky.B);
        Assert.Equal(1.0, sky.A);
        Assert.Equal("#38BDF8", sky.ToHex());

        var (h, s, l) = sky.ToHsl();
        var roundTripped = FlowColor.FromHsl(h, s, l, 0.5);
        Assert.InRange(Math.Abs(roundTripped.R - sky.R), 0, 1);
        Assert.InRange(Math.Abs(roundTripped.G - sky.G), 0, 1);
        Assert.InRange(Math.Abs(roundTripped.B - sky.B), 0, 1);
        Assert.Equal(0.5, roundTripped.A);
        Assert.Equal("#38BDF880", roundTripped.ToHex(includeAlpha: true));

        // Short #RGB / #RGBA parsing
        Assert.True(FlowColor.TryParseHex("#f0a8", out var shortColor));
        Assert.Equal(255, shortColor.R);
        Assert.Equal(0, shortColor.G);
        Assert.Equal(170, shortColor.B);
        Assert.InRange(shortColor.A, 0.52, 0.55);

        Assert.False(FlowColor.TryParseHex("not-a-color", out _));
    }

    [Fact]
    public void BezierCurve_EvaluatesPresetsAndGeneratesSvgPath()
    {
        Assert.InRange(BezierCurve.Linear.Evaluate(0.0), -1e-6, 1e-6);
        Assert.InRange(BezierCurve.Linear.Evaluate(0.37) - 0.37, -1e-4, 1e-4);
        Assert.InRange(BezierCurve.Linear.Evaluate(1.0) - 1.0, -1e-6, 1e-6);

        // EaseIn starts slow (< 0.5 at x=0.5), EaseOut starts fast (> 0.5 at x=0.5)
        Assert.True(BezierCurve.EaseIn.Evaluate(0.5) < 0.4);
        Assert.True(BezierCurve.EaseOut.Evaluate(0.5) > 0.6);
        Assert.InRange(BezierCurve.EaseInOut.Evaluate(0.5) - 0.5, -1e-4, 1e-4);

        // Invert runs from 1.0 down to 0.0
        Assert.Equal(1.0, BezierCurve.Invert.Evaluate(0.0));
        Assert.Equal(0.0, BezierCurve.Invert.Evaluate(1.0));
        Assert.InRange(BezierCurve.Invert.Evaluate(0.5) - 0.5, -1e-3, 1e-3);

        var samples = BezierCurve.SCurve.Sample(11);
        Assert.Equal(11, samples.Count);
        Assert.Equal(0.0, samples[0].X);
        Assert.Equal(1.0, samples[^1].X);

        var svg = BezierCurve.EaseInOut.ToSvgPath(200, 100, pad: 10);
        Assert.StartsWith("M 10 90 C ", svg);
        Assert.EndsWith("190 10", svg);
    }

    [Fact]
    public void FlowPropertyInspector_DiscoversAttributesAndCoalescesSliderEditsInUndoHistory()
    {
        var controller = new FlowController();
        var node = new NodeModel<CustomInspectorPayload>
        {
            Id = "fx-1",
            Type = "fx.blur",
            Data = new CustomInspectorPayload()
        };
        controller.AddNode(node, recordHistory: false);

        var props = FlowPropertyInspector.GetProperties(node);
        Assert.Equal(2, props.Count);
        Assert.Equal("Label", props[0].Name);     // Order = 1
        Assert.Equal("Intensity", props[1].Name); // Order = 2

        // Plain payload without [FlowProperty] exposes writable public properties automatically
        var plainProps = FlowPropertyInspector.GetProperties(typeof(PlainPayload));
        Assert.Equal(2, plainProps.Count);

        var dataChangedCount = 0;
        controller.NodeDataChanged += _ => dataChangedCount++;

        var t0 = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        // Simulate rapid slider drag: 50 -> 60 -> 70 -> 85 within 200ms -> should coalesce into ONE Undo entry
        Assert.True(FlowPropertyInspector.ApplyPropertyChange(controller, node, "Intensity", 60.0, coalesce: true, timestampUtc: t0));
        Assert.True(FlowPropertyInspector.ApplyPropertyChange(controller, node, "Intensity", 70.0, coalesce: true, timestampUtc: t0.AddMilliseconds(80)));
        Assert.True(FlowPropertyInspector.ApplyPropertyChange(controller, node, "Intensity", 85.0, coalesce: true, timestampUtc: t0.AddMilliseconds(160)));

        Assert.Equal(85.0, node.Data.Intensity);
        Assert.Equal(1, controller.History.UndoCount);
        Assert.Equal(3, dataChangedCount);

        // Edit after coalescing window expires -> creates a 2nd Undo entry
        Assert.True(FlowPropertyInspector.ApplyPropertyChange(controller, node, "Intensity", 95.0, coalesce: true, timestampUtc: t0.AddSeconds(2)));
        Assert.Equal(2, controller.History.UndoCount);

        // Undo 1 -> back to 85
        Assert.True(controller.Undo());
        Assert.Equal(85.0, node.Data.Intensity);

        // Undo 2 -> straight back to original 50 (skipping intermediate 60 & 70!)
        Assert.True(controller.Undo());
        Assert.Equal(50.0, node.Data.Intensity);

        // Redo restores 85 and notifies NodeDataChanged
        Assert.True(controller.Redo());
        Assert.Equal(85.0, node.Data.Intensity);
        Assert.Equal(7, dataChangedCount);
    }

    [Fact]
    public void PropertyEditorRegistry_ResolvesByKeyAndType()
    {
        var registry = new PropertyEditorRegistry();
        RenderFragment<PropertyEditorContext> keyFragment = _ => _ => { };
        RenderFragment<PropertyEditorContext> typeFragment = _ => _ => { };

        registry.RegisterByKey("select-options", keyFragment);
        registry.Register<FlowColor>(typeFragment);

        var selectProp = FlowPropertyInspector.GetProperties(typeof(SelectInputData))
            .First(p => p.Name == nameof(SelectInputData.Value));
        var colorProp = FlowPropertyInspector.GetProperties(typeof(ColorInputData))
            .First(p => p.Name == nameof(ColorInputData.Color));

        Assert.True(registry.TryResolve(selectProp, out var resolvedKey));
        Assert.Same(keyFragment, resolvedKey);

        Assert.True(registry.TryResolve(colorProp, out var resolvedType));
        Assert.Same(typeFragment, resolvedType);
    }

    [Fact]
    public void FlowNodeCatalog_SearchesFiltersAndInstantiatesStudioDefaults()
    {
        var catalog = FlowNodeCatalog.CreateWithStudioDefaults();
        Assert.Equal(6, catalog.All.Count);
        Assert.Contains("Entradas", catalog.Categories);

        var colorMatches = catalog.Search("color");
        Assert.Single(colorMatches);
        Assert.Equal(StudioNodeTypes.Color, colorMatches[0].Type);

        var curveNode = catalog.CreateNode(StudioNodeTypes.BezierCurve, x: 120, y: 240);
        Assert.IsType<NodeModel<BezierCurveInputData>>(curveNode);
        Assert.Equal(120, curveNode.X);
        Assert.Equal(240, curveNode.Y);
        Assert.Equal(3, curveNode.Ports.Count);
    }

    [Fact]
    public async Task EndToEnd_StudioInputNodesExecuteAndRoundTripThroughJsonSerializer()
    {
        var controller = new FlowController();

        var numNode = StudioNodeFactory.CreateNumberNode(x: 0, y: 0, id: "num-t", data: new NumberInputData
        {
            Title = "Factor T",
            Value = 0.25,
            Min = 0,
            Max = 1
        });
        var curveNode = StudioNodeFactory.CreateBezierCurveNode(x: 300, y: 0, id: "crv-1", data: new BezierCurveInputData
        {
            Title = "Easing",
            Curve = BezierCurve.EaseIn
        });
        var colorNode = StudioNodeFactory.CreateColorNode(x: 0, y: 200, id: "clr-1", data: new ColorInputData
        {
            Title = "Tint",
            Color = FlowColor.ParseHex("#EC4899"),
            ShowAlpha = true
        });

        controller.AddNode(numNode, recordHistory: false);
        controller.AddNode(curveNode, recordHistory: false);
        controller.AddNode(colorNode, recordHistory: false);

        var numOut = numNode.Ports.First(p => p.Type == PortType.Output);
        var crvInT = curveNode.Ports.First(p => p.Type == PortType.Input && p.Label == "T");
        var crvOutVal = curveNode.Ports.First(p => p.Type == PortType.Output && p.Label == "Value");
        var clrOutHex = colorNode.Ports.First(p => p.Type == PortType.Output && p.Label == "Hex");

        controller.AddEdge(new EdgeModel
        {
            Id = "e-num-crv",
            SourceNodeId = numNode.Id,
            SourcePortId = numOut.Id,
            TargetNodeId = curveNode.Id,
            TargetPortId = crvInT.Id
        }, recordHistory: false);

        // Execute with Layer 2 engine + Studio built-in executors
        var execRegistry = new NodeExecutorRegistry().RegisterStudioInputExecutors();
        await using var engine = new FlowExecutionEngine(controller, execRegistry);
        var summary = await engine.RunAllAsync();

        Assert.Equal(ExecutionRunStatus.Completed, summary.Status);
        Assert.True(engine.Cache.TryGetOutput<double>(curveNode.Id, crvOutVal.Id, out var evaluated));
        Assert.InRange(evaluated - BezierCurve.EaseIn.Evaluate(0.25), -1e-6, 1e-6);
        Assert.True(engine.Cache.TryGetOutput<string>(colorNode.Id, clrOutHex.Id, out var hexOut));
        Assert.Equal("#EC4899", hexOut);

        // Polymorphic JSON round-trip with Studio node types
        var serOptions = new FlowGraphSerializerOptions();
        serOptions.NodeTypes.RegisterStudioInputNodes();
        var serializer = new FlowGraphSerializer(serOptions);

        var json = serializer.Serialize(controller.Graph);
        var restored = serializer.Deserialize(json);

        Assert.Equal(3, restored.Nodes.Count);
        var restoredColor = Assert.IsType<NodeModel<ColorInputData>>(restored.Nodes[2]);
        Assert.Equal(FlowColor.ParseHex("#EC4899"), restoredColor.Data.Color);
        var restoredCurve = Assert.IsType<NodeModel<BezierCurveInputData>>(restored.Nodes[1]);
        Assert.Equal(BezierCurve.EaseIn, restoredCurve.Data.Curve);
    }
}
