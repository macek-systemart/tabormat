namespace Tabormat.Frontend.Services;

/// <summary>
/// Thin async wrapper over the browser's <c>localStorage</c>. Values are stored as raw strings
/// (no JSON quoting), so keys written by earlier versions of the app stay readable.
/// </summary>
public interface IBrowserStorage
{
    /// <summary>Returns the stored value, or <c>null</c> when the key does not exist.</summary>
    ValueTask<string?> GetAsync(string key);

    ValueTask SetAsync(string key, string value);

    ValueTask RemoveAsync(string key);
}
