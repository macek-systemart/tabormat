namespace Tabormat.Frontend.Services;

public enum ToastLevel
{
    Success,
    Error,
    Warning,
    Info
}

/// <summary>A toast that is currently on screen.</summary>
public sealed record ToastMessage(long Id, ToastLevel Level, string Message, TimeSpan Duration);

/// <summary>
/// Holds the toasts currently on screen. <c>ToastHost</c> renders them; every toast is removed
/// automatically after <see cref="ToastService.DefaultDuration"/> or earlier via <see cref="Dismiss"/>.
/// </summary>
public interface IToastService
{
    /// <summary>Snapshot of the active toasts, oldest first.</summary>
    IReadOnlyList<ToastMessage> Toasts { get; }

    /// <summary>
    /// Raised after <see cref="Toasts"/> changed. May be raised from a timer thread, so subscribers
    /// that touch UI state must marshal to their own context.
    /// </summary>
    event Action? OnChange;

    void Show(ToastLevel level, string message);

    /// <summary>Removes the toast; does nothing when it is already gone.</summary>
    void Dismiss(long id);
}
