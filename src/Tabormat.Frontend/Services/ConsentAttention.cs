using Microsoft.JSInterop;

namespace Tabormat.Frontend.Services;

/// <summary><see cref="IConsentAttention"/> over <c>window.TabormatConsentAttention</c> of <c>js/consent-boot.js</c>.</summary>
public sealed class ConsentAttention(IJSRuntime jsRuntime) : IConsentAttention
{
    /// <summary>How long the page must be visible and focused before a decision is taken.</summary>
    public const int DelayMilliseconds = 500;

    private DotNetObjectReference<ConsentAttention>? _reference;
    private Action<bool>? _onChange;

    public async ValueTask WatchAsync(Action<bool> onChange)
    {
        await StopAsync();
        _onChange = onChange;
        _reference = DotNetObjectReference.Create(this);
        await jsRuntime.InvokeVoidAsync("TabormatConsentAttention.watch", _reference, DelayMilliseconds);
    }

    /// <summary>Called by the script when the state changes.</summary>
    [JSInvokable]
    public void OnAttention(bool ready) => _onChange?.Invoke(ready);

    public async ValueTask StopAsync()
    {
        _onChange = null;
        var reference = _reference;
        if (reference is null)
        {
            return;
        }

        _reference = null;
        try
        {
            await jsRuntime.InvokeVoidAsync("TabormatConsentAttention.stop");
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException)
        {
            // The script or the circuit is gone: there is nothing left to stop.
        }
        finally
        {
            reference.Dispose();
        }
    }
}
