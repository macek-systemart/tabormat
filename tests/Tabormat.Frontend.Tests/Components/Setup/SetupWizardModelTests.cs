using Tabormat.Frontend.Components.Setup;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Setup;

[TestFixture]
public class SetupWizardModelTests
{
    [Test]
    public void ANewModel_OffersStarttlsOnThePortOfSubmission()
    {
        var model = new SetupWizardModel();

        Assert.Multiple(() =>
        {
            Assert.That(model.Request.SmtpSecurity, Is.EqualTo(OwnSmtpSecurity.StartTls));
            Assert.That(model.Request.SmtpPort, Is.EqualTo(587));
            Assert.That(model.PortText, Is.EqualTo("587"));
            Assert.That(model.Account, Is.Null);
            Assert.That(model.OrganizerId, Is.Null);
        });
    }

    // The passwords and the token have done their work once the account exists; the page keeps nothing it does not need.
    [Test]
    public void Complete_KeepsTheAccount_AndDropsTheSecrets()
    {
        var model = new SetupWizardModel();
        model.Request.SetupToken = "token";
        model.Request.Password = "heslo-vlastnika";
        model.Request.SmtpPassword = "heslo-smtp";
        model.Request.OrganizationName = "Orlíci z.s.";
        model.PasswordConfirm = "heslo-vlastnika";
        model.Code = "123456";
        var organizerId = Guid.NewGuid();

        model.Complete(new LoginResponse { OrganizerId = organizerId, Email = "vlastnik@orlici.example" });

        Assert.Multiple(() =>
        {
            Assert.That(model.OrganizerId, Is.EqualTo(organizerId));
            Assert.That(model.Request.OrganizationName, Is.EqualTo("Orlíci z.s."), "the name goes on the last screen");
            Assert.That(model.Request.SetupToken, Is.Empty);
            Assert.That(model.Request.Password, Is.Empty);
            Assert.That(model.Request.SmtpPassword, Is.Null);
            Assert.That(model.PasswordConfirm, Is.Empty);
            Assert.That(model.Code, Is.Empty);
        });
    }
}
