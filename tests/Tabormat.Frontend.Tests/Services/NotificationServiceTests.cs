using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Services;

[TestFixture]
public class NotificationServiceTests
{
    [Test]
    public void EachMethod_ShowsAToastOfItsLevel_WithTheMessageUnchanged()
    {
        var toasts = new FakeToastService();
        var sut = new NotificationService(toasts);

        sut.ShowSuccess("Přihláška byla odeslána.");
        sut.ShowError("Nepodařilo se uložit – zkuste to znovu.");
        sut.ShowWarning("Fotka se nenahrála.");
        sut.ShowInfo("Registrace se otevírá 1. 3.");

        Assert.That(toasts.History, Is.EqualTo(new[]
        {
            (ToastLevel.Success, "Přihláška byla odeslána."),
            (ToastLevel.Error, "Nepodařilo se uložit – zkuste to znovu."),
            (ToastLevel.Warning, "Fotka se nenahrála."),
            (ToastLevel.Info, "Registrace se otevírá 1. 3.")
        }));
    }
}
