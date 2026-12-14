using Microsoft.JSInterop;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary><see cref="IConsentRequestStash"/> without JS interop: holds the id of the request the way <c>js/consent-boot.js</c> would.</summary>
public sealed class FakeConsentRequestStash(string? requestId = null) : IConsentRequestStash
{
    /// <summary>The id the stash holds; null once it is cleared (or when the page was opened without a request).</summary>
    public string? RequestId { get; private set; } = requestId;

    public int ClearCount { get; private set; }

    /// <summary>Simulates the boot script not being there (blocked or failed to load): the interop call throws.</summary>
    public bool ScriptMissing { get; set; }

    public ValueTask<string?> GetAsync() =>
        ScriptMissing ? throw new JSException("TabormatConsent is not defined") : ValueTask.FromResult(RequestId);

    /// <summary>Simulates the boot script not being there when the id is cleared.</summary>
    public bool ClearThrows { get; set; }

    public ValueTask ClearAsync()
    {
        if (ClearThrows)
        {
            throw new JSException("TabormatConsent is not defined");
        }

        RequestId = null;
        ClearCount++;
        return ValueTask.CompletedTask;
    }
}
