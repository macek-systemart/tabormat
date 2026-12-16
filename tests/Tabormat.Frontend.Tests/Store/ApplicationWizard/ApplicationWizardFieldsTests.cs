using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;

namespace Tabormat.Frontend.Tests.Store.ApplicationWizard;

/// <summary>Which guardians the wizard asks for, i.e. whether it has the step „Zákonní zástupci“.</summary>
[TestFixture]
public class ApplicationWizardFieldsTests
{
    private static ApplicationFieldModes Fields(params (string, ApplicationFieldMode)[] modes) => ApplicationFieldModes.FromResponse(Modes(modes));

    [Test]
    public void TheGuardiansStep_IsThere_WhileAnyGuardianHasAFieldToFillIn()
    {
        var bothHidden = Fields((ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Hidden));
        var onlyTheSecond = Fields((ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Hidden));

        Assert.Multiple(() =>
        {
            Assert.That(ApplicationWizardFields.HasGuardians(Defaults), Is.True);
            Assert.That(ApplicationWizardFields.HasGuardians(bothHidden), Is.False);
            Assert.That(onlyTheSecond.HasPrimaryGuardian, Is.False);
            Assert.That(ApplicationWizardFields.HasGuardians(onlyTheSecond), Is.True);
        });
    }

    // The e-mail of the first guardian is the account's and cannot be changed: a step with nothing else has nothing to fill in.
    [Test]
    public void AFirstGuardianWithEveryFieldHidden_HasNoStep()
    {
        var fields = Fields(
            (ApplicationFieldCatalog.PrimaryGuardianName, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.PrimaryGuardianRelationship, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.PrimaryGuardianPhone, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.PrimaryGuardianAddress, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Hidden));

        Assert.That(ApplicationWizardFields.HasGuardians(fields), Is.False);
        Assert.That(ApplicationWizardRequests.Guardians(CreateReviewReadyState(), fields).PrimaryGuardian, Is.Null);
    }
}
