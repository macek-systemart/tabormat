using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// In-memory <see cref="IBrowserStorage"/> shared by all tests that would otherwise need JS interop.
/// <see cref="Seed"/> pre-populates a value synchronously (arrange step); the async members mirror the real contract.
/// </summary>
public sealed class FakeBrowserStorage : IBrowserStorage
{
    private readonly Dictionary<string, string?> _store = new();

    public void Seed(string key, string? value) => _store[key] = value;

    public ValueTask<string?> GetAsync(string key)
        => ValueTask.FromResult(_store.TryGetValue(key, out var value) ? value : null);

    public ValueTask SetAsync(string key, string value)
    {
        _store[key] = value;
        return ValueTask.CompletedTask;
    }

    public ValueTask RemoveAsync(string key)
    {
        _store.Remove(key);
        return ValueTask.CompletedTask;
    }
}
