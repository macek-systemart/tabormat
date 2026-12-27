using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;

namespace Tabormat.Frontend.Tests.Store.ApplicationWizard;

[TestFixture]
public class ApplicationWizardRequestsTests
{
    // D-055: the citizenship select's value is the ISO code the server stores, sent as it is (no „Jiná“ with a typed code).
    [TestCase("CZ")]
    [TestCase("SK")]
    [TestCase("US")]
    public void ChildInfo_SendsTheChosenCountryCode(string code)
    {
        var request = ApplicationWizardRequests.ChildInfo(new ApplicationWizardState { Nationality = code }, Defaults);

        Assert.That(request.Nationality, Is.EqualTo(code));
    }

    [Test]
    public void ChildInfo_SendsOtherInsuranceUnlessHidden()
    {
        var state = new ApplicationWizardState { HealthInsuranceCompanyOther = "Zahraniční pojišťovna" };
        var hidden = ApplicationFieldModes.FromResponse(Modes((ApplicationFieldCatalog.ChildInsurance, ApplicationFieldMode.Hidden)));

        Assert.That(ApplicationWizardRequests.ChildInfo(state, Defaults).HealthInsuranceCompanyOther, Is.EqualTo("Zahraniční pojišťovna"));
        Assert.That(ApplicationWizardRequests.ChildInfo(state, hidden).HealthInsuranceCompanyOther, Is.Null);
    }

    // The relationship is a choice of the parent: without one the request says so and does not make up „Jiný“.
    [TestCase(null)]
    [TestCase(Relationship.Mother)]
    public void Guardians_SendTheRelationshipAsChosen(Relationship? relationship)
    {
        var request = ApplicationWizardRequests.Guardians(new ApplicationWizardState { PrimaryGuardianRelationship = relationship }, Defaults);

        Assert.That(request.PrimaryGuardian!.Relationship, Is.EqualTo(relationship));
    }

    // A draft from the time the camp asked for everything: what it hides now goes empty, however the state is filled.
    [Test]
    public void HiddenFields_GoEmpty_WhateverTheStateHolds()
    {
        var camp = CreateCamp(c => c.FieldSettings = AllFields(ApplicationFieldMode.Hidden));
        var hidden = ApplicationFieldModes.FromResponse(camp.FieldSettings);
        var state = CreateReviewReadyState(s => s with { Nationality = "SK" });

        var child = ApplicationWizardRequests.ChildInfo(state, hidden);
        var guardians = ApplicationWizardRequests.Guardians(state, hidden);

        Assert.Multiple(() =>
        {
            Assert.That((child.FirstName, child.LastName), Is.EqualTo(("Jan", "Novák")));
            Assert.That((child.DateOfBirth, child.Gender, child.BirthNumber, child.HealthInsuranceCompanyId, child.HealthRestrictions), Is.EqualTo(((DateTime?)null, (Gender?)null, (string?)null, (Guid?)null, (string?)null)));
            Assert.That(child.Nationality, Is.EqualTo("CZ"), "nobody was asked: the default of the contract");
            Assert.That(guardians.PrimaryGuardian, Is.Null);
            Assert.That(guardians.SecondaryGuardian, Is.Null);
            Assert.That(ApplicationWizardRequests.Consents(state, camp, ConsentInfo()).ParentNote, Is.Null);
        });
    }

    [Test]
    public void Consents_SendsOnlyTheDisplayedItems_IncludingNegativeAnswersAndTheEmptySetFingerprint()
    {
        var other = Cancellation with { Key = Guid.NewGuid().ToString() };
        var info = ConsentInfo(Cancellation, other, Policy with { Mode = ApplicationFieldMode.Optional });
        var state = CreateReviewReadyState() with { AcceptedConsents = [ConsentKeys.DataProcessing, ConsentKeys.Terms, other.Key] };
        var sent = ApplicationWizardRequests.Consents(state, CreateCamp(), info);
        Assert.That(sent.ConsentFingerprint, Is.EqualTo(info.ConsentFingerprint));
        Assert.That(sent.CustomAnswers, Is.EqualTo(new Dictionary<string, bool> { [Cancellation.Key] = false, [other.Key] = true }));
        Assert.That(sent.DataProcessingConsent || sent.CampTermsConsent || sent.OrganizerPrivacyPolicyConsent, Is.False);
        Assert.That(sent.DataProcessingVersion, Is.Zero);
        Assert.That(sent.OrganizerPrivacyPolicyVersion, Is.EqualTo(Policy.PolicyVersion));
        Assert.That(sent.PrivacyPolicyConsentTextVersion, Is.EqualTo(Policy.Version));
        var empty = ConsentInfo();
        var none = ApplicationWizardRequests.Consents(state, CreateCamp(), empty);
        Assert.That(none.ConsentFingerprint, Is.EqualTo(empty.ConsentFingerprint));
        Assert.That(none.CustomAnswers, Is.Empty);
    }
    // The first guardian without some of its fields still goes with the account's e-mail; a hidden field of the second one is left out.
    [Test]
    public void HiddenFieldsOfAShownGuardian_GoEmpty_TheRestStays()
    {
        var fields = ApplicationFieldModes.FromResponse(Modes(
            (ApplicationFieldCatalog.PrimaryGuardianPhone, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.PrimaryGuardianRelationship, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.SecondaryGuardianEmail, ApplicationFieldMode.Hidden)));

        var request = ApplicationWizardRequests.Guardians(CreateReviewReadyState(), fields);

        Assert.Multiple(() =>
        {
            Assert.That((request.PrimaryGuardian!.FirstName, request.PrimaryGuardian.Email, request.PrimaryGuardian.Phone, request.PrimaryGuardian.Relationship),
                Is.EqualTo(("Jana", "jana.novakova@example.cz", string.Empty, (Relationship?)null)));
            Assert.That((request.SecondaryGuardian!.FirstName, request.SecondaryGuardian.Email, request.SecondaryGuardian.Phone, request.SecondaryGuardian.Address),
                Is.EqualTo(("Petr", (string?)null, "+420 608 222 333", "Nádražní 25")));
        });
    }

    // The step of a required second guardian has no checkbox to tick, so the request must not wait for it.
    [Test]
    public void ARequiredSecondGuardian_GoesWithoutTheCheckbox()
    {
        var required = ApplicationFieldModes.FromResponse(Modes((ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Required)));
        var state = CreateReviewReadyState(s => s with { HasSecondaryGuardian = false });

        Assert.That(ApplicationWizardRequests.Guardians(state, required).SecondaryGuardian?.FirstName, Is.EqualTo("Petr"));
        Assert.That(ApplicationWizardRequests.Guardians(state, Defaults).SecondaryGuardian, Is.Null);
    }

    // An optional answer the parent took back used to be left out of the request, and the server kept the one from the draft.
    [Test]
    public void CustomFieldValues_AnAnswerTakenBack_GoesAsNull_AndOneNeverGivenIsNotSent()
    {
        var (answered, takenBack, rewritten, untouched) = (Field("Plavec"), Field("Alergie"), Field("Přezdívka"), Field("Velikost trička"));
        var state = new[] { answered, takenBack, rewritten }.Aggregate(new ApplicationWizardState(), (s, f) => Answer(s, f, "původní"));
        state = ApplicationWizardReducers.ReduceRemoveApplicationWizardCustomFieldValueAction(state, new RemoveApplicationWizardCustomFieldValueAction(takenBack.Id));
        state = ApplicationWizardReducers.ReduceRemoveApplicationWizardCustomFieldValueAction(state, new RemoveApplicationWizardCustomFieldValueAction(rewritten.Id));
        state = Answer(state, rewritten, "nová");

        var request = ApplicationWizardRequests.CustomFieldValues(state, [answered, takenBack, rewritten, untouched]);

        Assert.That(request.Values.Select(v => (v.CustomFieldId, v.Value)), Is.EqualTo(new (Guid, object?)[] { (answered.Id, "původní"), (takenBack.Id, null), (rewritten.Id, "nová") }));
    }

    private static CustomFieldResponse Field(string label) => new() { Id = Guid.NewGuid(), Label = label, FieldType = CustomFieldType.ShortText };

    private static ApplicationWizardState Answer(ApplicationWizardState state, CustomFieldResponse field, string text) =>
        ApplicationWizardReducers.ReduceSetApplicationWizardCustomFieldValueAction(
            state, new SetApplicationWizardCustomFieldValueAction(new ApplicationWizardCustomFieldValue(field.Id, CustomFieldType.ShortText, StringValue: text)));
}
