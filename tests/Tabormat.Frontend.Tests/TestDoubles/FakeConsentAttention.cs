using Microsoft.JSInterop;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// <see cref="IConsentAttention"/> without JS interop. By default the page has the user's attention at once (the watch reports „ready“ as it starts), so the tests of
/// the page that click a button need not wait half a second; <see cref="StartReady"/> = false starts it without, and <see cref="Lose"/> and <see cref="Regain"/>
/// are the window going to the background and coming back after the delay.
/// </summary>
public sealed class FakeConsentAttention : IConsentAttention
{
    private Action<bool>? _onChange;

    public bool StartReady { get; set; } = true;

    /// <summary>Simulates the boot script not being there (blocked or failed to load): the interop call throws.</summary>
    public bool ScriptMissing { get; set; }

    public int Watches { get; private set; }

    public int Stops { get; private set; }

    public bool IsWatching => _onChange is not null;

    public ValueTask WatchAsync(Action<bool> onChange)
    {
        if (ScriptMissing)
        {
            throw new JSException("TabormatConsentAttention is not defined");
        }

        Watches++;
        _onChange = onChange;
        if (StartReady)
        {
            onChange(true);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask StopAsync()
    {
        Stops++;
        _onChange = null;
        return ValueTask.CompletedTask;
    }

    /// <summary>The page is hidden or the window loses focus.</summary>
    public void Lose() => _onChange?.Invoke(false);

    /// <summary>The page has been visible and focused for the whole delay.</summary>
    public void Regain() => _onChange?.Invoke(true);
}
