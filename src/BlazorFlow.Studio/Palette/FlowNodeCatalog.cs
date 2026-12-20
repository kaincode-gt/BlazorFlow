using BlazorFlow.Core.Models;
using BlazorFlow.Studio.Models;

namespace BlazorFlow.Studio.Palette;

/// <summary>
/// Catalog entry describing an addable node type in <c>FlowNodePalette</c>.
/// </summary>
public sealed record FlowNodeDescriptor(
    string Type,
    string Title,
    string Category,
    string Description,
    string Badge,
    string AccentColor,
    Func<double, double, NodeModel> Factory);

/// <summary>
/// Searchable, category-grouped catalog of node types for <c>FlowNodePalette</c>.
/// </summary>
public sealed class FlowNodeCatalog
{
    private readonly List<FlowNodeDescriptor> _descriptors = [];
    private readonly Dictionary<string, FlowNodeDescriptor> _byType = new(StringComparer.Ordinal);

    public IReadOnlyList<FlowNodeDescriptor> All => _descriptors;

    public IReadOnlyList<string> Categories => _descriptors
        .Select(d => d.Category)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public FlowNodeCatalog Register(FlowNodeDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.Type);

        if (_byType.TryGetValue(descriptor.Type, out var existing))
        {
            var idx = _descriptors.IndexOf(existing);
            if (idx >= 0) _descriptors[idx] = descriptor;
        }
        else
        {
            _descriptors.Add(descriptor);
        }

        _byType[descriptor.Type] = descriptor;
        return this;
    }

    public FlowNodeCatalog RegisterStudioInputDefaults()
    {
        Register(new FlowNodeDescriptor(
            StudioNodeTypes.Number,
            "Número / Slider",
            "Entradas",
            "Valor numérico con rango, paso y deslizador interactivo",
            "NUM",
            "#475c78",
            (x, y) => StudioNodeFactory.CreateNumberNode(x, y)));

        Register(new FlowNodeDescriptor(
            StudioNodeTypes.Text,
            "Texto",
            "Entradas",
            "Cadena de texto simple o multilínea",
            "TXT",
            "#555b73",
            (x, y) => StudioNodeFactory.CreateTextNode(x, y)));

        Register(new FlowNodeDescriptor(
            StudioNodeTypes.Boolean,
            "Booleano",
            "Entradas",
            "Interruptor ON / OFF",
            "BOOL",
            "#446357",
            (x, y) => StudioNodeFactory.CreateBooleanNode(x, y)));

        Register(new FlowNodeDescriptor(
            StudioNodeTypes.Select,
            "Selector",
            "Entradas",
            "Lista desplegable de opciones o enumerados",
            "ENUM",
            "#6e5f46",
            (x, y) => StudioNodeFactory.CreateSelectNode(x, y)));

        Register(new FlowNodeDescriptor(
            StudioNodeTypes.Color,
            "Color Picker",
            "Entradas",
            "Selector de color HEX / RGB / HSL / Alpha con vista previa",
            "CLR",
            "#6d4e5c",
            (x, y) => StudioNodeFactory.CreateColorNode(x, y)));

        Register(new FlowNodeDescriptor(
            StudioNodeTypes.BezierCurve,
            "Curva Bézier",
            "Entradas",
            "Curva paramétrica interactiva para easing, rampas y remapeo",
            "CRV",
            "#5d526e",
            (x, y) => StudioNodeFactory.CreateBezierCurveNode(x, y)));

        return this;
    }

    public IReadOnlyList<FlowNodeDescriptor> Search(string? query, string? category = null)
    {
        IEnumerable<FlowNodeDescriptor> seq = _descriptors;

        if (!string.IsNullOrWhiteSpace(category))
        {
            seq = seq.Where(d => string.Equals(d.Category, category, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            seq = seq.Where(d =>
                d.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                d.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                d.Category.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                d.Badge.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                d.Type.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return seq.ToArray();
    }

    public bool TryGet(string type, out FlowNodeDescriptor? descriptor)
        => _byType.TryGetValue(type, out descriptor);

    public NodeModel CreateNode(string type, double x = 0, double y = 0)
    {
        if (!_byType.TryGetValue(type, out var descriptor))
        {
            throw new KeyNotFoundException($"Node type '{type}' is not registered in FlowNodeCatalog.");
        }

        return descriptor.Factory(x, y);
    }

    public static FlowNodeCatalog CreateWithStudioDefaults()
        => new FlowNodeCatalog().RegisterStudioInputDefaults();
}
