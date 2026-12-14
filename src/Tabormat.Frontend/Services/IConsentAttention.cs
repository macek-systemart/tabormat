namespace Tabormat.Frontend.Services;

/// <summary>
/// Whether the consent page of the AI connection (<c>/pripojeni-ai</c>, D-119) has the user's attention: the page is visible and the browser window is focused.
/// A decision is taken only after that has held for half a second, and the wait starts again every time the page regains it: an application that opened the page
/// in a window of its own cannot steer the second click of a double click onto a button that has just appeared under the pointer (DoubleClickjacking).
/// Behind an interface, like <see cref="IConsentRequestStash"/>, so the page can be tested without a browser. <c>js/consent-boot.js</c> does the watching.
/// </summary>
public interface IConsentAttention
{
    /// <summary>
    /// Starts watching. <paramref name="onChange"/> is called with true once the page has been visible and focused for the delay, and with false at once when it
    /// stops being either; the state is „not ready“ until the first call. A watch that is already running is replaced. Throws <c>JSException</c> when the script is not there.
    /// </summary>
    ValueTask WatchAsync(Action<bool> onChange);

    /// <summary>The page is closing: the watch ends and the callback is not called any more.</summary>
    ValueTask StopAsync();
}
