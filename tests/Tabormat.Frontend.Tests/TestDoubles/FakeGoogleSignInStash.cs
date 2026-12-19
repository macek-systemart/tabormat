using Microsoft.JSInterop;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary><see cref="IGoogleSignInStash"/> without JS interop: holds the binding the way the sessionStorage of the tab would.</summary>
public sealed class FakeGoogleSignInStash : IGoogleSignInStash
{
    public GoogleSignInStashed? Held { get; set; }

    /// <summary>Simulates a browser that blocks the storage of the page.</summary>
    public bool Blocked { get; set; }

    public ValueTask SaveAsync(string binding, bool link)
    {
        if (Blocked)
        {
            throw new JSException("The operation is insecure.");
        }

        Held = new GoogleSignInStashed(binding, link);
        return ValueTask.CompletedTask;
    }

    public ValueTask<GoogleSignInStashed?> TakeAsync()
    {
        var held = Held;
        Held = null;
        return ValueTask.FromResult(held);
    }
}
