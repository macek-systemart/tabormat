namespace Tabormat.Frontend.Services;

/// <summary>
/// The binding of a sign-in with Google to the tab that started it: the page that sends the browser to Google keeps it here, the page Google's return lands on
/// (<c>/auth/google</c>) takes it and sends it with the ticket. Without it the ticket signs nobody in, so an address with a ticket that reached another browser
/// or tab is of no use there. In the <c>sessionStorage</c> of the tab: gone when the tab closes, never sent to a server by the browser.
/// </summary>
public interface IGoogleSignInStash
{
    /// <param name="link">The sign-in links Google to the signed-in account (Heslo a účet) instead of signing in.</param>
    ValueTask SaveAsync(string binding, bool link);

    /// <summary>The binding of this tab and whether it was a linking, removed at once; null when the tab has none (or its storage is blocked).</summary>
    ValueTask<GoogleSignInStashed?> TakeAsync();
}

public sealed record GoogleSignInStashed(string Binding, bool Link);
