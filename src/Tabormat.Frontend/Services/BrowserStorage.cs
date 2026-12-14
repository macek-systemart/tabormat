using Microsoft.JSInterop;

namespace Tabormat.Frontend.Services;

/// <summary>
/// <see cref="IBrowserStorage"/> over <c>window.localStorage</c>, called directly through JS interop
/// (Blazor binds <c>this</c> to <c>localStorage</c> when resolving the dotted identifier).
/// </summary>
public class BrowserStorage : IBrowserStorage
{
    private readonly IJSRuntime _jsRuntime;

    public BrowserStorage(IJSRuntime jsRuntime)
    {
        _jsRuntime = jsRuntime;
    }

    public ValueTask<string?> GetAsync(string key)
        => _jsRuntime.InvokeAsync<string?>("localStorage.getItem", key);

    public ValueTask SetAsync(string key, string value)
        => _jsRuntime.InvokeVoidAsync("localStorage.setItem", key, value);

    public ValueTask RemoveAsync(string key)
        => _jsRuntime.InvokeVoidAsync("localStorage.removeItem", key);
}
