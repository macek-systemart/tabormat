using NUnit.Framework;
using Tabormat.Frontend.Components.Parent.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

// The wizard keeps a fixed step index in the store; a camp without custom fields or documents skips those steps, and the
// stepper counts only the steps it shows (the page's NextFromConsents_*, BackFromReview_* and *_SkippedInStepper_*
// tests check the same through the rendered wizard).
[TestFixture]
public class ApplicationWizardStepsTests
{
    [Test]
    public void EveryStep_IsShown_WhenTheCampHasCustomFieldsAndDocuments()
    {
        var steps = new ApplicationWizardSteps(hasCustomFields: true, hasDocuments: true);

        Assert.That(steps.Active.Select(s => s.Title), Is.EqualTo(new[]
        {
            "Dítě", "Zákonní zástupci", "Doplňující údaje", "Souhlasy", "Dokumenty", "Kontrola"
        }));
        Assert.That(steps.WithAuth.First().Title, Is.EqualTo("Přihlášení"));
        Assert.That(steps.WithAuth, Has.Count.EqualTo(7));
    }

    [Test]
    public void ACampWithoutCustomFieldsAndDocuments_SkipsThoseSteps()
    {
        var steps = new ApplicationWizardSteps(hasCustomFields: false, hasDocuments: false);

        Assert.That(steps.Active, Has.Count.EqualTo(4));
        Assert.That(steps.Next(ApplicationWizardSteps.Guardians), Is.EqualTo(ApplicationWizardSteps.Consents));
        Assert.That(steps.Next(ApplicationWizardSteps.Consents), Is.EqualTo(ApplicationWizardSteps.Review));
        Assert.That(steps.Previous(ApplicationWizardSteps.Review), Is.EqualTo(ApplicationWizardSteps.Consents));
        Assert.That(steps.Previous(ApplicationWizardSteps.Consents), Is.EqualTo(ApplicationWizardSteps.Guardians));
    }

    [Test]
    public void ACampWithoutGuardians_SkipsTheirStep()
    {
        var steps = new ApplicationWizardSteps(hasCustomFields: true, hasDocuments: false, hasGuardians: false);

        Assert.That(steps.Active.Select(s => s.Title), Is.EqualTo(new[] { "Dítě", "Doplňující údaje", "Souhlasy", "Kontrola" }));
        Assert.That(steps.Next(ApplicationWizardSteps.ChildInfo), Is.EqualTo(ApplicationWizardSteps.CustomFields));
        Assert.That(steps.Previous(ApplicationWizardSteps.CustomFields), Is.EqualTo(ApplicationWizardSteps.ChildInfo));
        Assert.That((steps.ToVisual(ApplicationWizardSteps.CustomFields), steps.ToLogical(1)), Is.EqualTo((1, ApplicationWizardSteps.CustomFields)));
    }

    [TestCase(ApplicationWizardSteps.ChildInfo, 0)]
    [TestCase(ApplicationWizardSteps.Guardians, 1)]
    [TestCase(ApplicationWizardSteps.Consents, 2)]
    [TestCase(ApplicationWizardSteps.Documents, 3)]
    [TestCase(ApplicationWizardSteps.Review, 4)]
    public void TheStepperCountsOnlyTheShownSteps(int logical, int visual)
    {
        var steps = new ApplicationWizardSteps(hasCustomFields: false, hasDocuments: true);

        Assert.That(steps.ToVisual(logical), Is.EqualTo(visual));
        Assert.That(steps.ToLogical(visual), Is.EqualTo(logical));
    }

    [Test]
    public void ACampWithTransport_HasTheLogisticsStepBeforeTheReview()
    {
        var steps = new ApplicationWizardSteps(hasCustomFields: true, hasDocuments: true, hasTransport: true);

        Assert.That(steps.Active.Select(s => s.Title), Is.EqualTo(new[]
        {
            "Dítě", "Zákonní zástupci", "Doplňující údaje", "Souhlasy", "Dokumenty", "Doprava a předání", "Kontrola"
        }));
        Assert.That(steps.Next(ApplicationWizardSteps.Documents), Is.EqualTo(ApplicationWizardSteps.Logistics));
        Assert.That(steps.Next(ApplicationWizardSteps.Logistics), Is.EqualTo(ApplicationWizardSteps.Review));
        Assert.That(steps.Previous(ApplicationWizardSteps.Review), Is.EqualTo(ApplicationWizardSteps.Logistics));
        Assert.That(steps.WithAuth, Has.Count.EqualTo(8));
    }

    [Test]
    public void ACampWithoutTransport_SkipsTheLogisticsStep()
    {
        var steps = new ApplicationWizardSteps(hasCustomFields: true, hasDocuments: true, hasTransport: false);

        Assert.That(steps.Active.Select(s => s.Title), Does.Not.Contain("Doprava a předání"));
        Assert.That(steps.Next(ApplicationWizardSteps.Documents), Is.EqualTo(ApplicationWizardSteps.Review));
        Assert.That(steps.Previous(ApplicationWizardSteps.Review), Is.EqualTo(ApplicationWizardSteps.Documents));
    }

    [TestCase(ApplicationWizardSteps.Consents, 1)]
    [TestCase(ApplicationWizardSteps.Logistics, 2)]
    [TestCase(ApplicationWizardSteps.Review, 3)]
    public void TheStepperCountsTheLogisticsStep_WhenOnlyTransportIsOffered(int logical, int visual)
    {
        var steps = new ApplicationWizardSteps(hasCustomFields: false, hasDocuments: false, hasTransport: true);

        // Child (0) and guardians (1) come first, so the visual index of the consents is 2 and the others follow.
        Assert.That(steps.ToVisual(logical), Is.EqualTo(visual + 1));
        Assert.That(steps.ToLogical(visual + 1), Is.EqualTo(logical));
    }

    [Test]
    public void TheFirstAndLastSteps_AreTheBounds()
    {
        var steps = new ApplicationWizardSteps(hasCustomFields: true, hasDocuments: true);

        Assert.That(steps.Previous(ApplicationWizardSteps.ChildInfo), Is.EqualTo(ApplicationWizardSteps.ChildInfo));
        Assert.That(steps.Next(ApplicationWizardSteps.Review), Is.EqualTo(ApplicationWizardSteps.Review));
    }
}
