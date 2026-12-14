using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary><see cref="IThemeService"/> without JS interop: records every applied theme, answers the OS preference.</summary>
public sealed class FakeThemeService : IThemeService
{
    public List<bool> Applied { get; } = new();

    public bool? LastAppliedIsDark => Applied.Count == 0 ? null : Applied[^1];

    public bool SystemPrefersDark { get; set; }

    /// <summary>Simulates JS interop being unavailable (prerendering, no browser).</summary>
    public bool JsUnavailable { get; set; }

    public ValueTask ApplyThemeAsync(bool isDark)
    {
        Applied.Add(isDark);
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> GetSystemPrefersDarkAsync() =>
        JsUnavailable
            ? ValueTask.FromException<bool>(new InvalidOperationException("JS interop is not available."))
            : ValueTask.FromResult(SystemPrefersDark);
}
