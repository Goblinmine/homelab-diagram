using Microsoft.JSInterop;

namespace HomelabDiagram.App.Services;

/// <summary>Lazily imported js/editor.js module.</summary>
public sealed class JsBridge(IJSRuntime js) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    public async ValueTask<IJSObjectReference> Module() =>
        _module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/editor.js");
    private async ValueTask<IJSObjectReference> Module(CancellationToken cancellationToken) =>
        _module ??= await js.InvokeAsync<IJSObjectReference>("import", cancellationToken, "./js/editor.js");

    public async ValueTask InvokeVoid(string name, params object?[] args) => await (await Module()).InvokeVoidAsync(name, args);
    public async ValueTask InvokeVoid(CancellationToken cancellationToken, string name, params object?[] args) =>
        await (await Module(cancellationToken)).InvokeVoidAsync(name, cancellationToken, args);
    public async ValueTask<T> Invoke<T>(string name, params object?[] args) => await (await Module()).InvokeAsync<T>(name, args);
    public async ValueTask<T> Invoke<T>(CancellationToken cancellationToken, string name, params object?[] args) =>
        await (await Module(cancellationToken)).InvokeAsync<T>(name, cancellationToken, args);

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try { await _module.DisposeAsync(); } catch (JSDisconnectedException) { }
        }
    }
}
