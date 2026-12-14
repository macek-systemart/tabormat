namespace Tabormat.Frontend.Services;

public class NotificationService : INotificationService
{
    private readonly IToastService _toastService;

    public NotificationService(IToastService toastService)
    {
        _toastService = toastService;
    }

    public void ShowSuccess(string message) => _toastService.Show(ToastLevel.Success, message);
    public void ShowError(string message) => _toastService.Show(ToastLevel.Error, message);
    public void ShowWarning(string message) => _toastService.Show(ToastLevel.Warning, message);
    public void ShowInfo(string message) => _toastService.Show(ToastLevel.Info, message);
}
