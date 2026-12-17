using BlazorFlow.Core.Models;

namespace BlazorFlow.Execution;

/// <summary>
/// Maps <see cref="NodeModel.Type"/> discriminators to <see cref="INodeExecutor"/> implementations.
/// </summary>
public sealed class NodeExecutorRegistry
{
    private readonly Dictionary<string, INodeExecutor> _executors = new(StringComparer.Ordinal);
    private INodeExecutor? _fallbackExecutor;

    public IReadOnlyCollection<string> RegisteredTypes => _executors.Keys;

    public NodeExecutorRegistry Register(string nodeType, INodeExecutor executor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeType);
        ArgumentNullException.ThrowIfNull(executor);
        _executors[nodeType] = executor;
        return this;
    }

    public NodeExecutorRegistry Register<TData>(string nodeType, INodeExecutor<TData> executor)
        => Register(nodeType, (INodeExecutor)executor);

    public NodeExecutorRegistry Register(
        string nodeType,
        Func<NodeExecutionContext, CancellationToken, ValueTask<NodeExecutionResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Register(nodeType, new DelegateNodeExecutor(handler));
    }

    public NodeExecutorRegistry Register<TData>(
        string nodeType,
        Func<NodeModel<TData>, NodeExecutionContext, CancellationToken, ValueTask<NodeExecutionResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Register(nodeType, new TypedDelegateNodeExecutor<TData>(handler));
    }

    public NodeExecutorRegistry RegisterFallback(INodeExecutor? executor)
    {
        _fallbackExecutor = executor;
        return this;
    }

    public bool Unregister(string nodeType)
        => !string.IsNullOrEmpty(nodeType) && _executors.Remove(nodeType);

    public bool IsRegistered(string nodeType)
        => !string.IsNullOrEmpty(nodeType) && _executors.ContainsKey(nodeType);

    public bool TryGetExecutor(string nodeType, out INodeExecutor? executor)
    {
        if (!string.IsNullOrEmpty(nodeType) && _executors.TryGetValue(nodeType, out executor))
        {
            return true;
        }

        if (_fallbackExecutor is not null)
        {
            executor = _fallbackExecutor;
            return true;
        }

        executor = null;
        return false;
    }

    private sealed class DelegateNodeExecutor(
        Func<NodeExecutionContext, CancellationToken, ValueTask<NodeExecutionResult>> handler) : INodeExecutor
    {
        public ValueTask<NodeExecutionResult> ExecuteAsync(NodeExecutionContext context, CancellationToken cancellationToken)
            => handler(context, cancellationToken);
    }

    private sealed class TypedDelegateNodeExecutor<TData>(
        Func<NodeModel<TData>, NodeExecutionContext, CancellationToken, ValueTask<NodeExecutionResult>> handler) : INodeExecutor<TData>
    {
        public ValueTask<NodeExecutionResult> ExecuteAsync(
            NodeModel<TData> node,
            NodeExecutionContext context,
            CancellationToken cancellationToken)
            => handler(node, context, cancellationToken);
    }
}
