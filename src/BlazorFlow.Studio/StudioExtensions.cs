using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;
using BlazorFlow.Execution;
using BlazorFlow.Studio.Models;

namespace BlazorFlow.Studio;

/// <summary>
/// Extension methods wiring standard <c>BlazorFlow.Studio</c> input nodes into Layer 1 JSON serialization
/// and Layer 2 <see cref="FlowExecutionEngine"/> execution registries.
/// </summary>
public static class StudioExtensions
{
    public static FlowNodeTypeRegistry RegisterStudioInputNodes(this FlowNodeTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        return registry
            .RegisterDataType<NumberInputData>(StudioNodeTypes.Number)
            .RegisterDataType<TextInputData>(StudioNodeTypes.Text)
            .RegisterDataType<BooleanInputData>(StudioNodeTypes.Boolean)
            .RegisterDataType<SelectInputData>(StudioNodeTypes.Select)
            .RegisterDataType<ColorInputData>(StudioNodeTypes.Color)
            .RegisterDataType<BezierCurveInputData>(StudioNodeTypes.BezierCurve);
    }

    public static NodeExecutorRegistry RegisterStudioInputExecutors(this NodeExecutorRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<NumberInputData>(StudioNodeTypes.Number, (node, ctx, _) =>
            ValueTask.FromResult(ctx.FirstOutput(node.Data.GetEffectiveValue())));

        registry.Register<TextInputData>(StudioNodeTypes.Text, (node, ctx, _) =>
            ValueTask.FromResult(ctx.FirstOutput(node.Data.Value)));

        registry.Register<BooleanInputData>(StudioNodeTypes.Boolean, (node, ctx, _) =>
            ValueTask.FromResult(ctx.FirstOutput(node.Data.Value)));

        registry.Register<SelectInputData>(StudioNodeTypes.Select, (node, ctx, _) =>
            ValueTask.FromResult(ctx.FirstOutput(node.Data.Value)));

        registry.Register<ColorInputData>(StudioNodeTypes.Color, (node, ctx, _) =>
        {
            var outputs = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var port in node.Ports)
            {
                if (port.Type != PortType.Output) continue;
                if (string.Equals(port.Label, "Hex", StringComparison.OrdinalIgnoreCase))
                {
                    outputs[port.Id] = node.Data.Color.ToHex(includeAlpha: node.Data.ShowAlpha && node.Data.Color.A < 0.999);
                }
                else
                {
                    outputs[port.Id] = node.Data.Color;
                }
            }
            return ValueTask.FromResult(new NodeExecutionResult(outputs));
        });

        registry.Register<BezierCurveInputData>(StudioNodeTypes.BezierCurve, (node, ctx, _) =>
        {
            var hasT = ctx.TryGetInputByLabel<double>("T", out var t);
            var evaluated = hasT ? node.Data.Curve.Evaluate(t) : node.Data.Curve.Evaluate(0.5);

            var outputs = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var port in node.Ports)
            {
                if (port.Type != PortType.Output) continue;
                if (string.Equals(port.Label, "Value", StringComparison.OrdinalIgnoreCase))
                {
                    outputs[port.Id] = evaluated;
                }
                else
                {
                    outputs[port.Id] = node.Data.Curve;
                }
            }
            return ValueTask.FromResult(new NodeExecutionResult(outputs));
        });

        return registry;
    }
}
