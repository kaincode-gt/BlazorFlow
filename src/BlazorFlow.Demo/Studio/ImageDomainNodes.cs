using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;
using BlazorFlow.Studio.Inspector;
using BlazorFlow.Studio.Models;
using BlazorFlow.Studio.Palette;

namespace BlazorFlow.Demo.Studio;

public static class ImageDomainNodeTypes
{
    public const string Gradient = "fx.gradient";
    public const string Pattern = "fx.pattern";
    public const string ToneCurve = "fx.curve_grade";
    public const string ColorAdjust = "fx.color_adjust";
    public const string Blend = "fx.blend";
    public const string Viewer = "fx.viewer";
}

public enum GradientStyle
{
    Linear,
    Radial,
    Conic,
    Plasma
}

public enum PatternStyle
{
    Checker,
    Rings,
    Waves,
    Dots
}

public enum ToneChannel
{
    RGB,
    Red,
    Green,
    Blue,
    Luminance
}

public enum BlendMode
{
    Normal,
    Multiply,
    Screen,
    Overlay,
    Difference,
    Add
}

public enum ViewerBackdrop
{
    Checker,
    Dark,
    Light
}

public interface IImageDomainNodeData
{
    string Title { get; set; }
    string Badge { get; }
    string AccentColor { get; }
}

public sealed class GradientGeneratorData : IImageDomainNodeData
{
    public string Badge => "GRAD";
    public string AccentColor => "#475c78";

    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Gradiente Procedural";

    [FlowProperty(DisplayName = "Estilo", Group = "Generador", Order = 10)]
    public GradientStyle Style { get; set; } = GradientStyle.Linear;

    [FlowProperty(DisplayName = "Ángulo (°)", Group = "Generador", Order = 11, Min = 0, Max = 360, Step = 1, UseSlider = true)]
    public double Angle { get; set; } = 35;

    [FlowProperty(DisplayName = "Repeticiones", Group = "Generador", Order = 12, Min = 1, Max = 8, Step = 0.25, UseSlider = true)]
    public double Repeat { get; set; } = 1.0;

    [FlowProperty(DisplayName = "Ancho (px)", Group = "Resolución", Order = 20, Min = 64, Max = 384, Step = 32, UseSlider = true)]
    public int Width { get; set; } = 256;

    [FlowProperty(DisplayName = "Alto (px)", Group = "Resolución", Order = 21, Min = 64, Max = 384, Step = 32, UseSlider = true)]
    public int Height { get; set; } = 256;

    [FlowProperty(DisplayName = "Color A (fallback)", Group = "Colores", Order = 30)]
    public FlowColor FallbackColorA { get; set; } = FlowColor.ParseHex("#0EA5E9");

    [FlowProperty(DisplayName = "Color B (fallback)", Group = "Colores", Order = 31)]
    public FlowColor FallbackColorB { get; set; } = FlowColor.ParseHex("#EC4899");
}

public sealed class PatternGeneratorData : IImageDomainNodeData
{
    public string Badge => "PAT";
    public string AccentColor => "#44635f";

    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Patrón Procedural";

    [FlowProperty(DisplayName = "Patrón", Group = "Generador", Order = 10)]
    public PatternStyle Pattern { get; set; } = PatternStyle.Waves;

    [FlowProperty(DisplayName = "Frecuencia", Group = "Generador", Order = 11, Min = 1, Max = 24, Step = 0.5, UseSlider = true)]
    public double Frequency { get; set; } = 8.0;

    [FlowProperty(DisplayName = "Fase", Group = "Generador", Order = 12, Min = 0, Max = 6.28, Step = 0.1, UseSlider = true)]
    public double Phase { get; set; } = 0.0;

    [FlowProperty(DisplayName = "Ancho (px)", Group = "Resolución", Order = 20, Min = 64, Max = 384, Step = 32, UseSlider = true)]
    public int Width { get; set; } = 256;

    [FlowProperty(DisplayName = "Alto (px)", Group = "Resolución", Order = 21, Min = 64, Max = 384, Step = 32, UseSlider = true)]
    public int Height { get; set; } = 256;

    [FlowProperty(DisplayName = "Color A", Group = "Colores", Order = 30)]
    public FlowColor FallbackColorA { get; set; } = FlowColor.ParseHex("#0F172A");

    [FlowProperty(DisplayName = "Color B", Group = "Colores", Order = 31)]
    public FlowColor FallbackColorB { get; set; } = FlowColor.ParseHex("#38BDF8");
}

public sealed class ToneCurveFilterData : IImageDomainNodeData
{
    public string Badge => "TONE";
    public string AccentColor => "#5d526e";

    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Curva Tonal";

    [FlowProperty(DisplayName = "Canal", Group = "Filtro", Order = 10)]
    public ToneChannel Channel { get; set; } = ToneChannel.RGB;

    [FlowProperty(DisplayName = "Intensidad", Group = "Filtro", Order = 11, Min = 0, Max = 1, Step = 0.02, UseSlider = true)]
    public double Strength { get; set; } = 1.0;

    [FlowProperty(DisplayName = "Curva (fallback)", Group = "Filtro", Order = 12)]
    public BezierCurve FallbackCurve { get; set; } = BezierCurve.SCurve;
}

public sealed class ColorAdjustFilterData : IImageDomainNodeData
{
    public string Badge => "FX";
    public string AccentColor => "#6e5f46";

    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Ajuste de Color";

    [FlowProperty(DisplayName = "Brillo", Group = "Color", Order = 10, Min = -0.6, Max = 0.6, Step = 0.02, UseSlider = true)]
    public double Brightness { get; set; } = 0.0;

    [FlowProperty(DisplayName = "Contraste", Group = "Color", Order = 11, Min = -0.8, Max = 1.5, Step = 0.05, UseSlider = true)]
    public double Contrast { get; set; } = 0.15;

    [FlowProperty(DisplayName = "Saturación", Group = "Color", Order = 12, Min = 0.0, Max = 2.0, Step = 0.05, UseSlider = true)]
    public double Saturation { get; set; } = 1.15;

    [FlowProperty(DisplayName = "Viñeta", Group = "Óptica", Order = 20, Min = 0.0, Max = 1.0, Step = 0.02, UseSlider = true)]
    public double Vignette { get; set; } = 0.3;

    [FlowProperty(DisplayName = "Posterizar (0=off)", Group = "Estilizado", Order = 21, Min = 0, Max = 12, Step = 1, UseSlider = true)]
    public int PosterizeLevels { get; set; }
}

public sealed class BlendCompositeData : IImageDomainNodeData
{
    public string Badge => "MIX";
    public string AccentColor => "#6d4e5c";

    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Mezcla (Blend)";

    [FlowProperty(DisplayName = "Modo", Group = "Composición", Order = 10)]
    public BlendMode Mode { get; set; } = BlendMode.Screen;

    [FlowProperty(DisplayName = "Opacidad", Group = "Composición", Order = 11, Min = 0, Max = 1, Step = 0.02, UseSlider = true)]
    public double Opacity { get; set; } = 0.65;
}

public sealed class ImageViewerData : IImageDomainNodeData
{
    public string Badge => "OUT";
    public string AccentColor => "#446357";

    [FlowProperty(DisplayName = "Título", Group = "General", Order = 0)]
    public string Title { get; set; } = "Viewer / Output";

    [FlowProperty(DisplayName = "Mostrar histograma", Group = "Visor", Order = 10)]
    public bool ShowHistogram { get; set; } = true;

    [FlowProperty(DisplayName = "Fondo", Group = "Visor", Order = 11)]
    public ViewerBackdrop Backdrop { get; set; } = ViewerBackdrop.Checker;
}

public static class ImageDomainFactory
{
    public static NodeModel<GradientGeneratorData> CreateGradientNode(double x = 0, double y = 0, string? id = null, GradientGeneratorData? data = null)
    {
        var node = new NodeModel<GradientGeneratorData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = ImageDomainNodeTypes.Gradient,
            X = x,
            Y = y,
            Width = 236,
            Height = 136,
            Data = data ?? new GradientGeneratorData()
        };
        node.AddPort(PortType.Input, PortAlignment.Left, "color", maxConnections: 1, label: "Color A");
        node.AddPort(PortType.Input, PortAlignment.Left, "color", maxConnections: 1, label: "Color B");
        node.AddPort(PortType.Input, PortAlignment.Left, "number", maxConnections: 1, label: "Angle");
        node.AddPort(PortType.Output, PortAlignment.Right, "image", label: "Image");
        return node;
    }

    public static NodeModel<PatternGeneratorData> CreatePatternNode(double x = 0, double y = 0, string? id = null, PatternGeneratorData? data = null)
    {
        var node = new NodeModel<PatternGeneratorData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = ImageDomainNodeTypes.Pattern,
            X = x,
            Y = y,
            Width = 236,
            Height = 136,
            Data = data ?? new PatternGeneratorData()
        };
        node.AddPort(PortType.Input, PortAlignment.Left, "color", maxConnections: 1, label: "Color A");
        node.AddPort(PortType.Input, PortAlignment.Left, "color", maxConnections: 1, label: "Color B");
        node.AddPort(PortType.Input, PortAlignment.Left, "number", maxConnections: 1, label: "Freq");
        node.AddPort(PortType.Output, PortAlignment.Right, "image", label: "Image");
        return node;
    }

    public static NodeModel<ToneCurveFilterData> CreateToneCurveNode(double x = 0, double y = 0, string? id = null, ToneCurveFilterData? data = null)
    {
        var node = new NodeModel<ToneCurveFilterData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = ImageDomainNodeTypes.ToneCurve,
            X = x,
            Y = y,
            Width = 232,
            Height = 118,
            Data = data ?? new ToneCurveFilterData()
        };
        node.AddPort(PortType.Input, PortAlignment.Left, "image", maxConnections: 1, label: "Image");
        node.AddPort(PortType.Input, PortAlignment.Left, "curve", maxConnections: 1, label: "Curve");
        node.AddPort(PortType.Output, PortAlignment.Right, "image", label: "Image");
        return node;
    }

    public static NodeModel<ColorAdjustFilterData> CreateColorAdjustNode(double x = 0, double y = 0, string? id = null, ColorAdjustFilterData? data = null)
    {
        var node = new NodeModel<ColorAdjustFilterData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = ImageDomainNodeTypes.ColorAdjust,
            X = x,
            Y = y,
            Width = 232,
            Height = 122,
            Data = data ?? new ColorAdjustFilterData()
        };
        node.AddPort(PortType.Input, PortAlignment.Left, "image", maxConnections: 1, label: "Image");
        node.AddPort(PortType.Input, PortAlignment.Left, "number", maxConnections: 1, label: "Vignette");
        node.AddPort(PortType.Output, PortAlignment.Right, "image", label: "Image");
        return node;
    }

    public static NodeModel<BlendCompositeData> CreateBlendNode(double x = 0, double y = 0, string? id = null, BlendCompositeData? data = null)
    {
        var node = new NodeModel<BlendCompositeData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = ImageDomainNodeTypes.Blend,
            X = x,
            Y = y,
            Width = 232,
            Height = 132,
            Data = data ?? new BlendCompositeData()
        };
        node.AddPort(PortType.Input, PortAlignment.Left, "image", maxConnections: 1, label: "Base");
        node.AddPort(PortType.Input, PortAlignment.Left, "image", maxConnections: 1, label: "Layer");
        node.AddPort(PortType.Input, PortAlignment.Left, "number", maxConnections: 1, label: "Opacity");
        node.AddPort(PortType.Output, PortAlignment.Right, "image", label: "Image");
        return node;
    }

    public static NodeModel<ImageViewerData> CreateViewerNode(double x = 0, double y = 0, string? id = null, ImageViewerData? data = null)
    {
        var node = new NodeModel<ImageViewerData>
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Type = ImageDomainNodeTypes.Viewer,
            X = x,
            Y = y,
            Width = 220,
            Height = 104,
            Data = data ?? new ImageViewerData()
        };
        node.AddPort(PortType.Input, PortAlignment.Left, "image", maxConnections: 1, label: "Image");
        node.AddPort(PortType.Output, PortAlignment.Right, "image", label: "Image");
        return node;
    }

    public static FlowNodeCatalog RegisterImageDomainNodes(this FlowNodeCatalog catalog)
    {
        catalog.Register(new FlowNodeDescriptor(
            ImageDomainNodeTypes.Gradient,
            "Gradiente Procedural",
            "Generadores",
            "Gradiente lineal, radial, cónico o plasma",
            "GRAD",
            "#475c78",
            (x, y) => CreateGradientNode(x, y)));

        catalog.Register(new FlowNodeDescriptor(
            ImageDomainNodeTypes.Pattern,
            "Patrón Procedural",
            "Generadores",
            "Ondas, anillos, damero o puntos",
            "PAT",
            "#44635f",
            (x, y) => CreatePatternNode(x, y)));

        catalog.Register(new FlowNodeDescriptor(
            ImageDomainNodeTypes.ToneCurve,
            "Curva Tonal",
            "Filtros FX",
            "Remapea canales RGB/Luminancia con una Curva Bézier",
            "TONE",
            "#5d526e",
            (x, y) => CreateToneCurveNode(x, y)));

        catalog.Register(new FlowNodeDescriptor(
            ImageDomainNodeTypes.ColorAdjust,
            "Ajuste de Color",
            "Filtros FX",
            "Brillo, contraste, saturación, viñeta y posterización",
            "FX",
            "#6e5f46",
            (x, y) => CreateColorAdjustNode(x, y)));

        catalog.Register(new FlowNodeDescriptor(
            ImageDomainNodeTypes.Blend,
            "Mezcla (Blend)",
            "Composición",
            "Compone dos imágenes (Screen, Multiply, Overlay...)",
            "MIX",
            "#6d4e5c",
            (x, y) => CreateBlendNode(x, y)));

        catalog.Register(new FlowNodeDescriptor(
            ImageDomainNodeTypes.Viewer,
            "Viewer / Output",
            "Salida",
            "Destino principal del panel de previsualización",
            "OUT",
            "#446357",
            (x, y) => CreateViewerNode(x, y)));

        return catalog;
    }

    public static FlowNodeTypeRegistry RegisterImageDomainSerializerTypes(this FlowNodeTypeRegistry registry)
    {
        return registry
            .RegisterDataType<GradientGeneratorData>(ImageDomainNodeTypes.Gradient)
            .RegisterDataType<PatternGeneratorData>(ImageDomainNodeTypes.Pattern)
            .RegisterDataType<ToneCurveFilterData>(ImageDomainNodeTypes.ToneCurve)
            .RegisterDataType<ColorAdjustFilterData>(ImageDomainNodeTypes.ColorAdjust)
            .RegisterDataType<BlendCompositeData>(ImageDomainNodeTypes.Blend)
            .RegisterDataType<ImageViewerData>(ImageDomainNodeTypes.Viewer);
    }
}
