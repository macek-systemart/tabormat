using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// <see cref="IToastService"/> that only records <see cref="Show"/> calls; it never holds active toasts or raises events.
/// Use the real <see cref="ToastService"/> with a <c>FakeTimeProvider</c> when toast lifetime matters.
/// </summary>
public sealed class FakeToastService : IToastService
{
    public List<(ToastLevel Level, string Message)> History { get; } = new();

    public ToastLevel? LastLevel => History.Count == 0 ? null : History[^1].Level;

    public string? LastMessage => History.Count == 0 ? null : History[^1].Message;

    public int CallCount => History.Count;

    public IReadOnlyList<ToastMessage> Toasts => [];

    public event Action? OnChange { add { } remove { } }

    public void Show(ToastLevel level, string message) => History.Add((level, message));

    public void Dismiss(long id)
    {
    }
}
