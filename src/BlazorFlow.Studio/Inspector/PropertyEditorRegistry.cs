using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;
using Microsoft.AspNetCore.Components;

namespace BlazorFlow.Studio.Inspector;

/// <summary>
/// Context supplied to custom property editors registered in <see cref="PropertyEditorRegistry"/>.
/// </summary>
public sealed class PropertyEditorContext
{
    private readonly Action<object?, bool> _setValue;

    public FlowController Controller { get; }
    public NodeModel Node { get; }
    public FlowPropertyDescriptor Property { get; }
    public object? Value { get; }

    public PropertyEditorContext(
        FlowController controller,
        NodeModel node,
        FlowPropertyDescriptor property,
        object? value,
        Action<object?, bool> setValue)
    {
        Controller = controller;
        Node = node;
        Property = property;
        Value = value;
        _setValue = setValue;
    }

    /// <summary>
    /// Updates the inspected property through <see cref="FlowController"/> (with Undo/Redo and optional coalescing).
    /// </summary>
    public void SetValue(object? newValue, bool coalesce = false) => _setValue(newValue, coalesce);
}

/// <summary>
/// Extensible registry allowing applications to register custom Blazor <see cref="RenderFragment{TValue}"/>
/// property editors by property <see cref="Type"/> or explicit <see cref="FlowPropertyAttribute.EditorKey"/>.
/// </summary>
public sealed class PropertyEditorRegistry
{
    private readonly Dictionary<string, RenderFragment<PropertyEditorContext>> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Type, RenderFragment<PropertyEditorContext>> _byType = new();

    public PropertyEditorRegistry RegisterByKey(string editorKey, RenderFragment<PropertyEditorContext> template)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(editorKey);
        ArgumentNullException.ThrowIfNull(template);
        _byKey[editorKey] = template;
        return this;
    }

    public PropertyEditorRegistry Register<TValue>(RenderFragment<PropertyEditorContext> template)
        => Register(typeof(TValue), template);

    public PropertyEditorRegistry Register(Type propertyType, RenderFragment<PropertyEditorContext> template)
    {
        ArgumentNullException.ThrowIfNull(propertyType);
        ArgumentNullException.ThrowIfNull(template);
        _byType[propertyType] = template;
        return this;
    }

    public bool TryResolve(FlowPropertyDescriptor descriptor, out RenderFragment<PropertyEditorContext>? template)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (!string.IsNullOrWhiteSpace(descriptor.EditorKey) &&
            _byKey.TryGetValue(descriptor.EditorKey, out template))
        {
            return true;
        }

        if (_byType.TryGetValue(descriptor.PropertyType, out template))
        {
            return true;
        }

        var underlying = Nullable.GetUnderlyingType(descriptor.PropertyType);
        if (underlying is not null && _byType.TryGetValue(underlying, out template))
        {
            return true;
        }

        template = null;
        return false;
    }
}
