using BlazorFlow.Core.Models;
using BlazorFlow.Studio.Inspector;

namespace BlazorFlow.Studio.Models;

public static class StudioNodeTypes
{
    public const string Number = "studio.input.number";
    public const string Text = "studio.input.text";
    public const string Boolean = "studio.input.boolean";
    public const string Select = "studio.input.select";
    public const string Color = "studio.input.color";
    public const string BezierCurve = "studio.input.curve";
}

public interface IStudioNodeData
{
    string Title { get; set; }
}

public sealed class NumberInputData : IStudioNodeData
{
    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Número";

    [FlowProperty(DisplayName = "Valor", Group = "Valor", Order = 10, UseSlider = true)]
    public double Value { get; set; } = 0.5;

    [FlowProperty(DisplayName = "Mínimo", Group = "Rango", Order = 20)]
    public double Min { get; set; } = 0.0;

    [FlowProperty(DisplayName = "Máximo", Group = "Rango", Order = 21)]
    public double Max { get; set; } = 1.0;

    [FlowProperty(DisplayName = "Paso", Group = "Rango", Order = 22, Min = 0.0001, Max = 1000)]
    public double Step { get; set; } = 0.01;

    [FlowProperty(DisplayName = "Entero", Group = "Rango", Order = 23)]
    public bool IsInteger { get; set; }

    [FlowProperty(DisplayName = "Mostrar slider", Group = "Presentación", Order = 30)]
    public bool UseSlider { get; set; } = true;

    [FlowProperty(DisplayName = "Unidad", Group = "Presentación", Order = 31)]
    public string? Unit { get; set; }

    public double GetEffectiveValue()
    {
        var lo = Math.Min(Min, Max);
        var hi = Math.Max(Min, Max);
        var clamped = Math.Clamp(Value, lo, hi);
        return IsInteger ? Math.Round(clamped) : clamped;
    }
}

public sealed class TextInputData : IStudioNodeData
{
    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Texto";

    [FlowProperty(DisplayName = "Valor", Group = "Valor", Order = 10, Multiline = true)]
    public string Value { get; set; } = string.Empty;

    [FlowProperty(DisplayName = "Placeholder", Group = "Presentación", Order = 20)]
    public string Placeholder { get; set; } = "Escribe un valor...";

    [FlowProperty(DisplayName = "Multilínea", Group = "Presentación", Order = 21)]
    public bool Multiline { get; set; }
}

public sealed class BooleanInputData : IStudioNodeData
{
    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Interruptor";

    [FlowProperty(DisplayName = "Activo", Group = "Valor", Order = 10)]
    public bool Value { get; set; } = true;

    [FlowProperty(DisplayName = "Etiqueta ON", Group = "Presentación", Order = 20)]
    public string TrueLabel { get; set; } = "ON";

    [FlowProperty(DisplayName = "Etiqueta OFF", Group = "Presentación", Order = 21)]
    public string FalseLabel { get; set; } = "OFF";
}

public sealed class SelectInputData : IStudioNodeData
{
    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Selector";

    [FlowProperty(DisplayName = "Opción", Group = "Valor", Order = 10, EditorKey = "select-options")]
    public string Value { get; set; } = "Normal";

    [FlowPropertyIgnore]
    public List<string> Options { get; set; } = ["Normal", "Multiply", "Screen", "Overlay"];
}

public sealed class ColorInputData : IStudioNodeData
{
    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Color";

    [FlowProperty(DisplayName = "Color", Group = "Valor", Order = 10)]
    public FlowColor Color { get; set; } = FlowColor.AccentBlue;

    [FlowProperty(DisplayName = "Canal Alpha", Group = "Presentación", Order = 20)]
    public bool ShowAlpha { get; set; } = true;
}

public sealed class BezierCurveInputData : IStudioNodeData
{
    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Curva Bézier";

    [FlowProperty(DisplayName = "Curva", Group = "Valor", Order = 10)]
    public BezierCurve Curve { get; set; } = BezierCurve.EaseInOut;
}

/// <summary>
/// Convenience factory creating pre-wired standard Studio input nodes with typed ports.
/// </summary>
public static class StudioNodeFactory
{
    public static NodeModel<NumberInputData> CreateNumberNode(
        double x = 0,
        double y = 0,
        string? id = null,
        NumberInputData? data = null)
    {
        var node = new NodeModel<NumberInputData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = StudioNodeTypes.Number,
            X = x,
            Y = y,
            Width = 236,
            Height = 112,
            Data = data ?? new NumberInputData()
        };
        node.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Value");
        return node;
    }

    public static NodeModel<TextInputData> CreateTextNode(
        double x = 0,
        double y = 0,
        string? id = null,
        TextInputData? data = null)
    {
        var node = new NodeModel<TextInputData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = StudioNodeTypes.Text,
            X = x,
            Y = y,
            Width = 244,
            Height = 116,
            Data = data ?? new TextInputData()
        };
        node.AddPort(PortType.Output, PortAlignment.Right, "text", label: "Text");
        return node;
    }

    public static NodeModel<BooleanInputData> CreateBooleanNode(
        double x = 0,
        double y = 0,
        string? id = null,
        BooleanInputData? data = null)
    {
        var node = new NodeModel<BooleanInputData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = StudioNodeTypes.Boolean,
            X = x,
            Y = y,
            Width = 206,
            Height = 92,
            Data = data ?? new BooleanInputData()
        };
        node.AddPort(PortType.Output, PortAlignment.Right, "bool", label: "Flag");
        return node;
    }

    public static NodeModel<SelectInputData> CreateSelectNode(
        double x = 0,
        double y = 0,
        string? id = null,
        SelectInputData? data = null)
    {
        var node = new NodeModel<SelectInputData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = StudioNodeTypes.Select,
            X = x,
            Y = y,
            Width = 228,
            Height = 104,
            Data = data ?? new SelectInputData()
        };
        node.AddPort(PortType.Output, PortAlignment.Right, "text", label: "Choice");
        return node;
    }

    public static NodeModel<ColorInputData> CreateColorNode(
        double x = 0,
        double y = 0,
        string? id = null,
        ColorInputData? data = null)
    {
        var node = new NodeModel<ColorInputData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = StudioNodeTypes.Color,
            X = x,
            Y = y,
            Width = 248,
            Height = 172,
            Data = data ?? new ColorInputData()
        };
        node.AddPort(PortType.Output, PortAlignment.Right, "color", label: "Color");
        node.AddPort(PortType.Output, PortAlignment.Right, "text", label: "Hex");
        return node;
    }

    public static NodeModel<BezierCurveInputData> CreateBezierCurveNode(
        double x = 0,
        double y = 0,
        string? id = null,
        BezierCurveInputData? data = null)
    {
        var node = new NodeModel<BezierCurveInputData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = StudioNodeTypes.BezierCurve,
            X = x,
            Y = y,
            Width = 256,
            Height = 224,
            Data = data ?? new BezierCurveInputData()
        };
        node.AddPort(PortType.Input, PortAlignment.Left, "number", maxConnections: 1, label: "T");
        node.AddPort(PortType.Output, PortAlignment.Right, "curve", label: "Curve");
        node.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Value");
        return node;
    }
}
