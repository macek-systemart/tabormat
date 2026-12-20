using Microsoft.JSInterop;

namespace Tabormat.Frontend.Components.Auth;

/// <summary>
/// The browser's side of passkeys: the module <c>wwwroot/js/passkey.js</c> (a script of our own origin), imported the first time a component needs it. The
/// server makes the options and verifies every answer; this only hands them over.
/// </summary>
public sealed class PasskeyBrowser(IJSRuntime js) : IAsyncDisposable
{
    public const string ModulePath = "./js/passkey.js";

    private IJSObjectReference? _module;

    /// <summary>Whether the browser can make and use passkeys; false also when the module does not load.</summary>
    public async Task<bool> IsSupportedAsync()
    {
        try
        {
            return await (await ModuleAsync()).InvokeAsync<bool>("isSupported");
        }
        catch (JSException)
        {
            return false;
        }
    }

    /// <summary>Makes a passkey for the options of a registration.</summary>
    public async Task<PasskeyBrowserResult> CreateAsync(string optionsJson) =>
        await (await ModuleAsync()).InvokeAsync<PasskeyBrowserResult>("create", optionsJson);

    /// <summary>Signs in with a passkey for the options of a sign-in.</summary>
    public async Task<PasskeyBrowserResult> GetAsync(string optionsJson) =>
        await (await ModuleAsync()).InvokeAsync<PasskeyBrowserResult>("get", optionsJson);

    private async ValueTask<IJSObjectReference> ModuleAsync() =>
        _module ??= await js.InvokeAsync<IJSObjectReference>("import", ModulePath);

    public async ValueTask DisposeAsync()
    {
        if (_module is null)
        {
            return;
        }

        try
        {
            await _module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // The page is gone with the module.
        }
    }
}

/// <summary>
/// The answer of the browser: <c>ok</c> with the JSON of the credential, <c>cancelled</c> when the person closed the dialog or had no passkey here (the browser
/// does not tell the two apart on purpose), <c>exists</c> when the authenticator already holds a passkey of this account (a registration only),
/// <c>error</c> for anything else.
/// </summary>
public sealed record PasskeyBrowserResult(string Status, string? Json)
{
    public bool IsOk => Status == "ok" && !string.IsNullOrEmpty(Json);

    public bool IsCancelled => Status == "cancelled";

    public bool IsExisting => Status == "exists";
}
