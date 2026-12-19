using Microsoft.JSInterop;

namespace Tabormat.Frontend.Services;

/// <summary><see cref="IGoogleSignInStash"/> over <c>window.sessionStorage</c>, called directly through JS interop like <see cref="BrowserStorage"/>.</summary>
public class GoogleSignInStash(IJSRuntime jsRuntime) : IGoogleSignInStash
{
    private const string BindingKey = "tabormat.googleSignIn.binding";
    private const string LinkKey = "tabormat.googleSignIn.link";

    public async ValueTask SaveAsync(string binding, bool link)
    {
        await jsRuntime.InvokeVoidAsync("sessionStorage.setItem", BindingKey, binding);
        await jsRuntime.InvokeVoidAsync("sessionStorage.setItem", LinkKey, link ? "1" : "0");
    }

    public async ValueTask<GoogleSignInStashed?> TakeAsync()
    {
        try
        {
            var binding = await jsRuntime.InvokeAsync<string?>("sessionStorage.getItem", BindingKey);
            var link = await jsRuntime.InvokeAsync<string?>("sessionStorage.getItem", LinkKey);
            await jsRuntime.InvokeVoidAsync("sessionStorage.removeItem", BindingKey);
            await jsRuntime.InvokeVoidAsync("sessionStorage.removeItem", LinkKey);
            return string.IsNullOrEmpty(binding) ? null : new GoogleSignInStashed(binding, link == "1");
        }
        catch (JSException)
        {
            // The browser blocks the storage of the tab: there is no binding to send, and the page says the sign-in cannot be finished here.
            return null;
        }
    }
}
