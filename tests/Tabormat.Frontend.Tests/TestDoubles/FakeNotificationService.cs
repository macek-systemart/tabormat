using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// <see cref="INotificationService"/> that records every notification in order (<see cref="History"/>) and exposes the
/// messages of each level, so a test asserts both what was shown and at which level.
/// </summary>
public sealed class FakeNotificationService : INotificationService
{
    public List<(ToastLevel Level, string Message)> History { get; } = new();

    public IReadOnlyList<string> SuccessMessages => Messages(ToastLevel.Success);
    public IReadOnlyList<string> ErrorMessages => Messages(ToastLevel.Error);
    public IReadOnlyList<string> WarningMessages => Messages(ToastLevel.Warning);
    public IReadOnlyList<string> InfoMessages => Messages(ToastLevel.Info);

    public string? LastSuccessMessage => SuccessMessages.LastOrDefault();
    public string? LastErrorMessage => ErrorMessages.LastOrDefault();
    public string? LastWarningMessage => WarningMessages.LastOrDefault();
    public string? LastInfoMessage => InfoMessages.LastOrDefault();

    public void ShowSuccess(string message) => History.Add((ToastLevel.Success, message));
    public void ShowError(string message) => History.Add((ToastLevel.Error, message));
    public void ShowWarning(string message) => History.Add((ToastLevel.Warning, message));
    public void ShowInfo(string message) => History.Add((ToastLevel.Info, message));

    private List<string> Messages(ToastLevel level) =>
        History.Where(h => h.Level == level).Select(h => h.Message).ToList();
}
