using Microsoft.JSInterop;

namespace Tabormat.Frontend.Services;

/// <summary><see cref="IConsentRequestStash"/> over <c>window.TabormatConsent</c> of <c>js/consent-boot.js</c> (sessionStorage of this tab, memory when it is blocked).</summary>
public class ConsentRequestStash(IJSRuntime jsRuntime) : IConsentRequestStash
{
    public ValueTask<string?> GetAsync() => jsRuntime.InvokeAsync<string?>("TabormatConsent.get");

    public ValueTask ClearAsync() => jsRuntime.InvokeVoidAsync("TabormatConsent.clear");
}
