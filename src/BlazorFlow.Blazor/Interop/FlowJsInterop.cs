using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace BlazorFlow.Blazor.Interop;

public sealed class FlowJsInterop : IAsyncDisposable
{
    private const string ModulePath = "./_content/BlazorFlow.Blazor/blazorflow.engine.js";

    private readonly Lazy<Task<IJSObjectReference>> _moduleTask;
    private readonly string _engineId = Guid.NewGuid().ToString("N");
    private DotNetObjectReference<FlowJsInterop>? _selfRef;
    private bool _isInitialized;
    private bool _isDisposed;

    public event Action<ViewportState>? ClientViewportChanged;
    public event Action<IReadOnlyList<NodeMovedArgs>>? ClientNodesMoved;
    public event Action<IReadOnlyList<NodeResizedArgs>>? ClientNodesResized;
    public event Action<SelectionChangedArgs>? ClientSelectionChanged;
    public event Action<ConnectionArgs>? ClientEdgeConnected;
    public event Action<DeleteSelectionArgs>? ClientDeleteSelection;
    public event Action<VisibilityChangedArgs>? ClientVisibleNodesChanged;
    public event Action? ClientUndo;
    public event Action? ClientRedo;

    public FlowJsInterop(IJSRuntime jsRuntime)
    {
        ArgumentNullException.ThrowIfNull(jsRuntime);
        _moduleTask = new Lazy<Task<IJSObjectReference>>(
            () => jsRuntime.InvokeAsync<IJSObjectReference>("import", ModulePath).AsTask());
    }

    public async ValueTask InitializeAsync(
        ElementReference container,
        ElementReference canvas,
        ElementReference nodesLayer,
        ViewportState viewport,
        BackgroundOptionsDto background,
        SnapOptionsDto snap,
        ConnectionOptionsDto connection,
        double minZoom = 0.1,
        double maxZoom = 4.0,
        VirtualizationOptionsDto? virtualization = null)
    {
        if (_isDisposed)
        {
            return;
        }

        var module = await _moduleTask.Value;
        _selfRef ??= DotNetObjectReference.Create(this);

        var options = new
        {
            viewport = ViewportDto.FromState(viewport),
            background,
            snap,
            connection,
            virtualization = virtualization ?? new VirtualizationOptionsDto(true, 240, 0.35, 200),
            minZoom,
            maxZoom
        };

        await module.InvokeVoidAsync(
            "createEngine",
            _engineId,
            container,
            canvas,
            nodesLayer,
            _selfRef,
            options);

        _isInitialized = true;
    }

    public async ValueTask<VisibilityChangedArgs?> ApplyBatchAsync(GraphBatchDto batch)
    {
        if (!_isInitialized || _isDisposed) return null;
        var module = await _moduleTask.Value;
        return await module.InvokeAsync<VisibilityChangedArgs?>("applyBatch", _engineId, batch);
    }

    public async ValueTask<VisibilityChangedArgs?> SetVirtualizationOptionsAsync(VirtualizationOptionsDto virtualization)
    {
        if (!_isInitialized || _isDisposed) return null;
        var module = await _moduleTask.Value;
        return await module.InvokeAsync<VisibilityChangedArgs?>("setVirtualizationOptions", _engineId, virtualization);
    }

    public async ValueTask SetViewportAsync(ViewportState viewport)
    {
        if (!_isInitialized || _isDisposed) return;
        var module = await _moduleTask.Value;
        await module.InvokeVoidAsync("setViewport", _engineId, ViewportDto.FromState(viewport));
    }

    public async ValueTask SetBackgroundAsync(BackgroundOptionsDto background)
    {
        if (!_isInitialized || _isDisposed) return;
        var module = await _moduleTask.Value;
        await module.InvokeVoidAsync("setBackground", _engineId, background);
    }

    public async ValueTask SetSnapAsync(SnapOptionsDto snap)
    {
        if (!_isInitialized || _isDisposed) return;
        var module = await _moduleTask.Value;
        await module.InvokeVoidAsync("setSnap", _engineId, snap);
    }

    public async ValueTask SetConnectionOptionsAsync(ConnectionOptionsDto connection)
    {
        if (!_isInitialized || _isDisposed) return;
        var module = await _moduleTask.Value;
        await module.InvokeVoidAsync("setConnectionOptions", _engineId, connection);
    }

    public async ValueTask<ViewportState?> ZoomByAsync(double factor)
    {
        if (!_isInitialized || _isDisposed) return null;
        var module = await _moduleTask.Value;
        var dto = await module.InvokeAsync<ViewportDto?>("zoomBy", _engineId, factor);
        return dto?.ToState();
    }

    public async ValueTask<ViewportState?> ResetViewportAsync()
    {
        if (!_isInitialized || _isDisposed) return null;
        var module = await _moduleTask.Value;
        var dto = await module.InvokeAsync<ViewportDto?>("resetViewport", _engineId);
        return dto?.ToState();
    }

    public async ValueTask<ViewportState?> FitViewAsync(double padding = 48)
    {
        if (!_isInitialized || _isDisposed) return null;
        var module = await _moduleTask.Value;
        var dto = await module.InvokeAsync<ViewportDto?>("fitView", _engineId, padding);
        return dto?.ToState();
    }

    public async ValueTask AttachMinimapAsync(ElementReference minimapCanvas, MinimapOptionsDto options)
    {
        if (!_isInitialized || _isDisposed) return;
        var module = await _moduleTask.Value;
        await module.InvokeVoidAsync("attachMinimap", _engineId, minimapCanvas, options);
    }

    public async ValueTask UpdateMinimapOptionsAsync(MinimapOptionsDto options)
    {
        if (!_isInitialized || _isDisposed) return;
        var module = await _moduleTask.Value;
        await module.InvokeVoidAsync("updateMinimapOptions", _engineId, options);
    }

    public async ValueTask DetachMinimapAsync()
    {
        if (!_isInitialized || _isDisposed) return;
        var module = await _moduleTask.Value;
        await module.InvokeVoidAsync("detachMinimap", _engineId);
    }

    [JSInvokable]
    public void OnClientViewportChanged(ViewportDto viewport)
    {
        if (_isDisposed) return;
        ClientViewportChanged?.Invoke(viewport.ToState());
    }

    [JSInvokable]
    public void OnClientNodesMoved(List<NodeMovedArgs> updates)
    {
        if (_isDisposed) return;
        ClientNodesMoved?.Invoke(updates);
    }

    [JSInvokable]
    public void OnClientNodesResized(List<NodeResizedArgs> updates)
    {
        if (_isDisposed) return;
        ClientNodesResized?.Invoke(updates);
    }

    [JSInvokable]
    public void OnClientSelectionChanged(SelectionChangedArgs selection)
    {
        if (_isDisposed) return;
        ClientSelectionChanged?.Invoke(selection);
    }

    [JSInvokable]
    public void OnClientEdgeConnected(ConnectionArgs args)
    {
        if (_isDisposed) return;
        ClientEdgeConnected?.Invoke(args);
    }

    [JSInvokable]
    public void OnClientDeleteSelection(DeleteSelectionArgs args)
    {
        if (_isDisposed) return;
        ClientDeleteSelection?.Invoke(args);
    }

    [JSInvokable]
    public void OnClientVisibleNodesChanged(VisibilityChangedArgs visibility)
    {
        if (_isDisposed) return;
        ClientVisibleNodesChanged?.Invoke(visibility);
    }

    [JSInvokable]
    public void OnClientUndo()
    {
        if (_isDisposed) return;
        ClientUndo?.Invoke();
    }

    [JSInvokable]
    public void OnClientRedo()
    {
        if (_isDisposed) return;
        ClientRedo?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;

        if (_moduleTask.IsValueCreated)
        {
            try
            {
                var module = await _moduleTask.Value;
                if (_isInitialized)
                {
                    await module.InvokeVoidAsync("disposeEngine", _engineId);
                }
                await module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // Ignore disconnect during Blazor Server circuit teardown.
            }
        }

        _selfRef?.Dispose();
    }
}
