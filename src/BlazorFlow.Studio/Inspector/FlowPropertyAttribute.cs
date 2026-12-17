namespace BlazorFlow.Studio.Inspector;

/// <summary>
/// Declarative metadata attribute used by <c>FlowNodeInspector</c> to render editable property controls
/// automatically for any node's data payload.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class FlowPropertyAttribute : Attribute
{
    public string? DisplayName { get; set; }
    public string Group { get; set; } = "General";
    public string? Description { get; set; }
    public int Order { get; set; }
    public double Min { get; set; } = double.NaN;
    public double Max { get; set; } = double.NaN;
    public double Step { get; set; } = double.NaN;
    public bool UseSlider { get; set; }
    public bool Multiline { get; set; }
    public bool ReadOnly { get; set; }
    public bool Hidden { get; set; }
    public string? EditorKey { get; set; }
    public string[]? Options { get; set; }
}

/// <summary>
/// Excludes a public property from automatic rendering in <c>FlowNodeInspector</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class FlowPropertyIgnoreAttribute : Attribute
{
}
