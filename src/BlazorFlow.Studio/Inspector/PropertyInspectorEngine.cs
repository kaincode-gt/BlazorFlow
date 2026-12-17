using System.Collections.Concurrent;
using System.Reflection;
using BlazorFlow.Core.Commands;
using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;

namespace BlazorFlow.Studio.Inspector;

/// <summary>
/// Describes a single inspectable/editable property on a node's payload object.
/// </summary>
public sealed class FlowPropertyDescriptor
{
    public PropertyInfo PropertyInfo { get; }
    public string Name => PropertyInfo.Name;
    public Type PropertyType => PropertyInfo.PropertyType;
    public string DisplayName { get; }
    public string Group { get; }
    public string? Description { get; }
    public int Order { get; }
    public double? Min { get; }
    public double? Max { get; }
    public double? Step { get; }
    public bool UseSlider { get; }
    public bool Multiline { get; }
    public bool ReadOnly { get; }
    public string? EditorKey { get; }
    public IReadOnlyList<string>? Options { get; }

    internal FlowPropertyDescriptor(PropertyInfo propertyInfo, FlowPropertyAttribute? attr)
    {
        PropertyInfo = propertyInfo;
        DisplayName = string.IsNullOrWhiteSpace(attr?.DisplayName)
            ? FormatDisplayName(propertyInfo.Name)
            : attr.DisplayName;
        Group = string.IsNullOrWhiteSpace(attr?.Group) ? "General" : attr.Group;
        Description = attr?.Description;
        Order = attr?.Order ?? 100;
        Min = attr is not null && !double.IsNaN(attr.Min) ? attr.Min : null;
        Max = attr is not null && !double.IsNaN(attr.Max) ? attr.Max : null;
        Step = attr is not null && !double.IsNaN(attr.Step) ? attr.Step : null;
        UseSlider = attr?.UseSlider ?? false;
        Multiline = attr?.Multiline ?? false;
        ReadOnly = (attr?.ReadOnly ?? false) || !propertyInfo.CanWrite || propertyInfo.SetMethod is null || !propertyInfo.SetMethod.IsPublic;
        EditorKey = attr?.EditorKey;
        Options = attr?.Options;
    }

    public object? GetValue(object target) => PropertyInfo.GetValue(target);

    public void SetValue(object target, object? value)
    {
        if (ReadOnly) return;
        PropertyInfo.SetValue(target, value);
    }

    private static string FormatDisplayName(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        var chars = new List<char>(name.Length + 4) { name[0] };
        for (var i = 1; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && char.IsLower(name[i - 1]))
            {
                chars.Add(' ');
            }
            chars.Add(name[i]);
        }
        return new string(chars.ToArray());
    }
}

/// <summary>
/// Undoable and coalesceable property mutation command for <see cref="FlowNodeInspector"/> and inline input nodes.
/// Consecutive edits (e.g., dragging a slider or Bézier handle) within <see cref="CoalesceWindow"/> merge into a single Undo entry.
/// </summary>
public sealed class SetNodePropertyCommand : INodeDataCommand, IMergeableFlowCommand
{
    private readonly string _nodeId;
    private readonly FlowPropertyDescriptor _descriptor;
    private readonly object? _oldValue;
    private readonly string[] _affectedNodeIds;

    private object? _newValue;
    private DateTimeOffset _timestampUtc;

    public string NodeId => _nodeId;
    public string PropertyName => _descriptor.Name;
    public bool AllowCoalesce { get; }
    public TimeSpan CoalesceWindow { get; }
    public string Description => $"Edit {_descriptor.DisplayName} on '{_nodeId}'";
    public IReadOnlyList<string> AffectedNodeIds => _affectedNodeIds;

    public SetNodePropertyCommand(
        string nodeId,
        FlowPropertyDescriptor descriptor,
        object? oldValue,
        object? newValue,
        bool allowCoalesce = false,
        TimeSpan? coalesceWindow = null,
        DateTimeOffset? timestampUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        ArgumentNullException.ThrowIfNull(descriptor);

        _nodeId = nodeId;
        _descriptor = descriptor;
        _oldValue = oldValue;
        _newValue = newValue;
        AllowCoalesce = allowCoalesce;
        CoalesceWindow = coalesceWindow ?? TimeSpan.FromMilliseconds(500);
        _timestampUtc = timestampUtc ?? DateTimeOffset.UtcNow;
        _affectedNodeIds = [nodeId];
    }

    public void Execute(FlowGraph graph)
    {
        if (TryGetTarget(graph, out var node, out var target))
        {
            _descriptor.SetValue(target!, _newValue);
            node!.MarkDirty();
        }
    }

    public void Undo(FlowGraph graph)
    {
        if (TryGetTarget(graph, out var node, out var target))
        {
            _descriptor.SetValue(target!, _oldValue);
            node!.MarkDirty();
        }
    }

    public bool TryMergeWith(IFlowCommand nextCommand)
    {
        if (!AllowCoalesce ||
            nextCommand is not SetNodePropertyCommand next ||
            !next.AllowCoalesce ||
            !string.Equals(_nodeId, next._nodeId, StringComparison.Ordinal) ||
            !string.Equals(_descriptor.Name, next._descriptor.Name, StringComparison.Ordinal))
        {
            return false;
        }

        var delta = next._timestampUtc - _timestampUtc;
        if (delta < TimeSpan.Zero || delta > CoalesceWindow)
        {
            return false;
        }

        _newValue = next._newValue;
        _timestampUtc = next._timestampUtc;
        return true;
    }

    private bool TryGetTarget(FlowGraph graph, out NodeModel? node, out object? target)
    {
        if (graph.TryGetNode(_nodeId, out node) && node is not null)
        {
            target = node.UntypedData ?? node;
            return true;
        }

        target = null;
        return false;
    }
}

/// <summary>
/// Discovers inspectable properties on node payloads and applies edits through <see cref="FlowController"/>
/// with Undo/Redo coalescing and <see cref="FlowController.NodeDataChanged"/> notifications.
/// </summary>
public static class FlowPropertyInspector
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<FlowPropertyDescriptor>> DescriptorCache = new();

    public static object? GetInspectableTarget(NodeModel? node)
        => node?.UntypedData;

    public static IReadOnlyList<FlowPropertyDescriptor> GetProperties(NodeModel? node)
    {
        var target = GetInspectableTarget(node);
        return target is null ? Array.Empty<FlowPropertyDescriptor>() : GetProperties(target.GetType());
    }

    public static IReadOnlyList<FlowPropertyDescriptor> GetProperties(Type dataType)
    {
        ArgumentNullException.ThrowIfNull(dataType);
        return DescriptorCache.GetOrAdd(dataType, BuildDescriptors);
    }

    public static bool ApplyPropertyChange(
        FlowController controller,
        NodeModel node,
        FlowPropertyDescriptor descriptor,
        object? newValue,
        bool coalesce = false,
        bool recordHistory = true,
        TimeSpan? coalesceWindow = null,
        DateTimeOffset? timestampUtc = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(descriptor);

        if (descriptor.ReadOnly)
        {
            return false;
        }

        var target = GetInspectableTarget(node);
        if (target is null)
        {
            return false;
        }

        var oldValue = descriptor.GetValue(target);
        if (Equals(oldValue, newValue))
        {
            return false;
        }

        var command = new SetNodePropertyCommand(
            node.Id,
            descriptor,
            oldValue,
            newValue,
            allowCoalesce: coalesce,
            coalesceWindow: coalesceWindow,
            timestampUtc: timestampUtc);

        controller.ExecuteCommand(command, recordHistory: recordHistory, propertyName: descriptor.Name);
        return true;
    }

    /// <summary>
    /// Convenience overload to edit a named property on a node's payload with Undo/Redo &amp; coalescing support.
    /// </summary>
    public static bool ApplyPropertyChange(
        FlowController controller,
        NodeModel node,
        string propertyName,
        object? newValue,
        bool coalesce = false,
        bool recordHistory = true,
        TimeSpan? coalesceWindow = null,
        DateTimeOffset? timestampUtc = null)
    {
        var descriptor = GetProperties(node)
            .FirstOrDefault(p => string.Equals(p.Name, propertyName, StringComparison.Ordinal));

        if (descriptor is null)
        {
            return false;
        }

        return ApplyPropertyChange(
            controller,
            node,
            descriptor,
            newValue,
            coalesce,
            recordHistory,
            coalesceWindow,
            timestampUtc);
    }

    private static IReadOnlyList<FlowPropertyDescriptor> BuildDescriptors(Type dataType)
    {
        var props = dataType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var attributed = new List<FlowPropertyDescriptor>();
        var unattributed = new List<FlowPropertyDescriptor>();

        foreach (var prop in props)
        {
            if (prop.GetIndexParameters().Length > 0 || !prop.CanRead)
            {
                continue;
            }

            if (prop.GetCustomAttribute<FlowPropertyIgnoreAttribute>() is not null)
            {
                continue;
            }

            var attr = prop.GetCustomAttribute<FlowPropertyAttribute>();
            if (attr is not null)
            {
                if (!attr.Hidden)
                {
                    attributed.Add(new FlowPropertyDescriptor(prop, attr));
                }
            }
            else if (prop.CanWrite && prop.SetMethod is { IsPublic: true })
            {
                unattributed.Add(new FlowPropertyDescriptor(prop, null));
            }
        }

        // If the type explicitly uses [FlowProperty], honor those first; otherwise expose public writable properties automatically
        var chosen = attributed.Count > 0 ? attributed : unattributed;
        return chosen
            .OrderBy(d => d.Order)
            .ThenBy(d => d.DisplayName, StringComparer.Ordinal)
            .ToArray();
    }
}
