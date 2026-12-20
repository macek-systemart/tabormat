using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Shared.Enums;
using R = Tabormat.Frontend.Store.ApplicationWizard.ApplicationWizardReducers;

namespace Tabormat.Frontend.Tests.Store.ApplicationWizard;

[TestFixture]
public class ApplicationWizardReducersTests
{
    private const int LastStep = 6;
    private static readonly Guid DocumentSlot = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid FieldId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Dictionary<string, string> Errors = new() { ["FirstName"] = "Jméno je povinné." };

    private static ApplicationWizardState WithErrors(int step) => new() { CurrentStep = step, ValidationErrors = Errors };

    [Test]
    public void InsuranceSelection_ClearsTheOtherVariant()
    {
        var id = Guid.NewGuid();
        var other = R.ReduceSetChildHealthInsuranceCompanyOtherAction(new ApplicationWizardState { HealthInsuranceCompanyId = id }, new SetChildHealthInsuranceCompanyOtherAction("Jiná"));
        Assert.That(other.HealthInsuranceCompanyId, Is.Null);
        Assert.That(other.HealthInsuranceCompanyOther, Is.EqualTo("Jiná"));

        var listed = R.ReduceSetChildHealthInsuranceCompanyAction(other, new SetChildHealthInsuranceCompanyAction(id));
        Assert.That(listed.HealthInsuranceCompanyId, Is.EqualTo(id));
        Assert.That(listed.HealthInsuranceCompanyOther, Is.Null);
    }

    // ===== Step navigation =====

    [TestCase(-1, 0)]
    [TestCase(0, 0)]
    [TestCase(3, 3)]
    [TestCase(LastStep, LastStep)]
    [TestCase(99, LastStep)]
    public void SetStep_ClampsToTheWizardSteps_AndClearsErrors(int requested, int expected)
    {
        var result = R.ReduceSetApplicationWizardStepAction(WithErrors(2), new SetApplicationWizardStepAction(requested));

        Assert.Multiple(() =>
        {
            Assert.That(result.CurrentStep, Is.EqualTo(expected));
            Assert.That(result.ValidationErrors, Is.Empty);
        });
    }

    [TestCase(0, 1)]
    [TestCase(LastStep - 1, LastStep)]
    [TestCase(LastStep, LastStep)]
    public void NextStep_StopsAtTheLastStep_AndClearsErrors(int current, int expected)
    {
        var result = R.ReduceNextApplicationWizardStepAction(WithErrors(current));

        Assert.Multiple(() =>
        {
            Assert.That(result.CurrentStep, Is.EqualTo(expected));
            Assert.That(result.ValidationErrors, Is.Empty);
        });
    }

    [TestCase(LastStep, LastStep - 1)]
    [TestCase(1, 0)]
    [TestCase(0, 0)]
    public void PreviousStep_StopsAtTheFirstStep_AndClearsErrors(int current, int expected)
    {
        var result = R.ReducePreviousApplicationWizardStepAction(WithErrors(current));

        Assert.Multiple(() =>
        {
            Assert.That(result.CurrentStep, Is.EqualTo(expected));
            Assert.That(result.ValidationErrors, Is.Empty);
        });
    }

    // ===== Field setters: each changes exactly its own member =====

    private static readonly ApplicationWizardState Empty = new();

    private static IEnumerable<TestCaseData> FieldSetters()
    {
        var insurer = Guid.NewGuid();
        var draft = Guid.NewGuid();
        yield return Set("child first name", s => R.ReduceSetChildFirstNameAction(s, new("Šárka")), Empty with { FirstName = "Šárka" });
        yield return Set("child last name", s => R.ReduceSetChildLastNameAction(s, new("Nováková")), Empty with { LastName = "Nováková" });
        yield return Set("date of birth", s => R.ReduceSetChildDateOfBirthAction(s, new(new DateOnly(2015, 3, 14))), Empty with { DateOfBirth = new DateOnly(2015, 3, 14) });
        yield return Set("gender", s => R.ReduceSetChildGenderAction(s, new(Gender.Female)), Empty with { Gender = Gender.Female });
        yield return Set("nationality", s => R.ReduceSetChildNationalityAction(s, new("SK")), Empty with { Nationality = "SK" });
        yield return Set("saved nationality", s => R.ReduceSetChildSavedNationalityAction(s, new("SK")), Empty with { SavedNationality = "SK" });
        yield return Set("birth number", s => R.ReduceSetChildBirthNumberAction(s, new("150314/1234")), Empty with { BirthNumber = "150314/1234" });
        yield return Set("health insurer", s => R.ReduceSetChildHealthInsuranceCompanyAction(s, new(insurer)), Empty with { HealthInsuranceCompanyId = insurer });
        yield return Set("health restrictions", s => R.ReduceSetChildHealthRestrictionsAction(s, new("Alergie na ořechy")), Empty with { HealthRestrictions = "Alergie na ořechy" });
        yield return Set("primary first name", s => R.ReduceSetPrimaryGuardianFirstNameAction(s, new("Jana")), Empty with { PrimaryGuardianFirstName = "Jana" });
        yield return Set("primary last name", s => R.ReduceSetPrimaryGuardianLastNameAction(s, new("Nováková")), Empty with { PrimaryGuardianLastName = "Nováková" });
        yield return Set("primary relationship", s => R.ReduceSetPrimaryGuardianRelationshipAction(s, new(Relationship.Mother)), Empty with { PrimaryGuardianRelationship = Relationship.Mother });
        yield return Set("primary e-mail", s => R.ReduceSetPrimaryGuardianEmailAction(s, new("jana@test.cz")), Empty with { PrimaryGuardianEmail = "jana@test.cz" });
        yield return Set("primary phone", s => R.ReduceSetPrimaryGuardianPhoneAction(s, new("+420 777 111 222")), Empty with { PrimaryGuardianPhone = "+420 777 111 222" });
        yield return Set("primary address", s => R.ReduceSetPrimaryGuardianAddressAction(s, new("Lesní 1, Jihlava")), Empty with { PrimaryGuardianAddress = "Lesní 1, Jihlava" });
        yield return Set("secondary first name", s => R.ReduceSetSecondaryGuardianFirstNameAction(s, new("Petr")), Empty with { SecondaryGuardianFirstName = "Petr" });
        yield return Set("secondary last name", s => R.ReduceSetSecondaryGuardianLastNameAction(s, new("Novák")), Empty with { SecondaryGuardianLastName = "Novák" });
        yield return Set("secondary relationship", s => R.ReduceSetSecondaryGuardianRelationshipAction(s, new(Relationship.Father)), Empty with { SecondaryGuardianRelationship = Relationship.Father });
        yield return Set("secondary e-mail", s => R.ReduceSetSecondaryGuardianEmailAction(s, new("petr@test.cz")), Empty with { SecondaryGuardianEmail = "petr@test.cz" });
        yield return Set("secondary phone", s => R.ReduceSetSecondaryGuardianPhoneAction(s, new("+420 777 333 444")), Empty with { SecondaryGuardianPhone = "+420 777 333 444" });
        yield return Set("secondary address", s => R.ReduceSetSecondaryGuardianAddressAction(s, new("Polní 2, Třebíč")), Empty with { SecondaryGuardianAddress = "Polní 2, Třebíč" });
        yield return Set("data processing consent", s => R.ReduceSetDataProcessingConsentAction(s, new(true)), Empty with { DataProcessingConsent = true });
        yield return Set("camp terms consent", s => R.ReduceSetCampTermsConsentAction(s, new(true)), Empty with { CampTermsConsent = true });
        yield return Set("organizer privacy consent", s => R.ReduceSetOrganizerPrivacyPolicyConsentAction(s, new(true)), Empty with { OrganizerPrivacyPolicyConsent = true });
        yield return Set("organizer privacy text", s => R.ReduceSetOrganizerPrivacyPolicyContentAction(s, new("Zásady", 3)),
            Empty with { OrganizerPrivacyPolicyContent = "Zásady", OrganizerPrivacyPolicyVersion = 3 });
        yield return Set("organizer consent texts", s => R.ReduceSetOrganizerConsentTextsAction(s, new("Zpracování", 2, "Potvrzení", 4)),
            Empty with { DataProcessingText = "Zpracování", DataProcessingVersion = 2, PrivacyPolicyConsentText = "Potvrzení", PrivacyPolicyConsentTextVersion = 4 });
        yield return Set("parent note", s => R.ReduceSetParentNoteAction(s, new("Přijedeme později.")), Empty with { ParentNote = "Přijedeme později." });
        yield return Set("draft application", s => R.ReduceSetApplicationWizardDraftApplicationIdAction(s, new(draft)), Empty with { DraftApplicationId = draft });
        yield return Set("validation errors", s => R.ReduceSetApplicationWizardValidationErrorsAction(s, new(Errors)), Empty with { ValidationErrors = Errors });
    }

    private static TestCaseData Set(string name, Func<ApplicationWizardState, ApplicationWizardState> reduce, ApplicationWizardState expected) =>
        new TestCaseData(reduce, expected).SetArgDisplayNames(name);

    [TestCaseSource(nameof(FieldSetters))]
    public void Setter_ChangesOnlyItsMember(Func<ApplicationWizardState, ApplicationWizardState> reduce, ApplicationWizardState expected)
    {
        Assert.That(reduce(Empty), Is.EqualTo(expected));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Consent_CanBeWithdrawn(bool initial)
    {
        var state = Empty with { DataProcessingConsent = initial, CampTermsConsent = initial, OrganizerPrivacyPolicyConsent = initial };

        var result = R.ReduceSetOrganizerPrivacyPolicyConsentAction(
            R.ReduceSetCampTermsConsentAction(
                R.ReduceSetDataProcessingConsentAction(state, new(!initial)), new(!initial)), new(!initial));

        Assert.That(result, Is.EqualTo(Empty with
        {
            DataProcessingConsent = !initial, CampTermsConsent = !initial, OrganizerPrivacyPolicyConsent = !initial
        }));
    }

    // ===== Second guardian: unticking it must not keep (and later submit) their personal data =====

    private static readonly ApplicationWizardState WithSecondGuardian = Empty with
    {
        HasSecondaryGuardian = true,
        SecondaryGuardianFirstName = "Petr",
        SecondaryGuardianLastName = "Novák",
        SecondaryGuardianRelationship = Relationship.Father,
        SecondaryGuardianEmail = "petr@test.cz",
        SecondaryGuardianPhone = "+420 777 333 444",
        SecondaryGuardianAddress = "Polní 2, Třebíč"
    };

    [Test]
    public void SetHasSecondaryGuardianFalse_ClearsAllSecondaryGuardianFields()
    {
        var result = R.ReduceSetHasSecondaryGuardianAction(WithSecondGuardian, new SetHasSecondaryGuardianAction(false));

        Assert.That(result, Is.EqualTo(Empty));
    }

    [Test]
    public void SetHasSecondaryGuardianTrue_KeepsEnteredFields()
    {
        var result = R.ReduceSetHasSecondaryGuardianAction(WithSecondGuardian with { HasSecondaryGuardian = false }, new SetHasSecondaryGuardianAction(true));

        Assert.That(result, Is.EqualTo(WithSecondGuardian));
    }

    // ===== Documents and custom fields: upsert into a new dictionary =====

    [Test]
    public void SetUploadedDocument_ReplacesTheSlot_WithoutMutatingThePreviousState()
    {
        var first = new ApplicationWizardUploadedDocument(DocumentSlot, Guid.NewGuid(), "posudek.pdf", ApplicationDocumentStatus.PendingReview, new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc));
        var second = first with { DocumentId = Guid.NewGuid(), FileName = "posudek-novy.pdf" };
        var before = R.ReduceSetApplicationWizardUploadedDocumentAction(Empty, new(first));

        var after = R.ReduceSetApplicationWizardUploadedDocumentAction(before, new(second));

        Assert.Multiple(() =>
        {
            Assert.That(after.UploadedDocuments, Is.EqualTo(new Dictionary<Guid, ApplicationWizardUploadedDocument> { [DocumentSlot] = second }));
            Assert.That(before.UploadedDocuments, Is.EqualTo(new Dictionary<Guid, ApplicationWizardUploadedDocument> { [DocumentSlot] = first }));
            Assert.That(Empty.UploadedDocuments, Is.Empty);
        });
    }

    // B-023: a restored draft replaces the state; "Začít znovu" empties it but keeps what was loaded for the account.
    [Test]
    public void RestoreDraft_ReplacesTheState()
    {
        var restored = new ApplicationWizardState { FirstName = "Jan", DraftApplicationId = Guid.NewGuid() };

        Assert.That(R.ReduceRestoreApplicationWizardDraftAction(WithErrors(3), new(restored)), Is.SameAs(restored));
    }

    [Test]
    public void StartOver_EmptiesTheState_KeepingTheAccountEmailAndThePolicy()
    {
        var filled = new ApplicationWizardState
        {
            CurrentStep = 3,
            FirstName = "Jan",
            DraftApplicationId = Guid.NewGuid(),
            PrimaryGuardianEmail = "ucet@example.cz",
            OrganizerPrivacyPolicyContent = "Zásady",
            OrganizerPrivacyPolicyVersion = 2,
            DataProcessingText = "Zpracování",
            DataProcessingVersion = 3,
            PrivacyPolicyConsentText = "Potvrzení",
            PrivacyPolicyConsentTextVersion = 4,
        };

        var result = R.ReduceStartApplicationWizardOverAction(filled);

        Assert.Multiple(() =>
        {
            Assert.That(result.CurrentStep, Is.EqualTo(0));
            Assert.That(result.FirstName, Is.Empty);
            Assert.That(result.DraftApplicationId, Is.Null);
            Assert.That(result.PrimaryGuardianEmail, Is.EqualTo("ucet@example.cz"));
            Assert.That(result.OrganizerPrivacyPolicyContent, Is.EqualTo("Zásady"));
            Assert.That(result.OrganizerPrivacyPolicyVersion, Is.EqualTo(2));
            Assert.That((result.DataProcessingText, result.DataProcessingVersion), Is.EqualTo(("Zpracování", 3)), "the organizer's texts stay loaded");
            Assert.That((result.PrivacyPolicyConsentText, result.PrivacyPolicyConsentTextVersion), Is.EqualTo(("Potvrzení", 4)));
        });
    }

    // B-066: a removed document leaves its requirement missing again; the previous state stays as it was.
    [Test]
    public void RemoveUploadedDocument_ForgetsTheSlot_WithoutMutatingThePreviousState()
    {
        var uploaded = new ApplicationWizardUploadedDocument(DocumentSlot, Guid.NewGuid(), "posudek.pdf", ApplicationDocumentStatus.PendingReview, new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc));
        var before = R.ReduceSetApplicationWizardUploadedDocumentAction(Empty, new(uploaded));

        var after = R.ReduceRemoveApplicationWizardUploadedDocumentAction(before, new(DocumentSlot));

        Assert.Multiple(() =>
        {
            Assert.That(after.UploadedDocuments, Is.Empty);
            Assert.That(before.UploadedDocuments, Is.EqualTo(new Dictionary<Guid, ApplicationWizardUploadedDocument> { [DocumentSlot] = uploaded }));
            Assert.That(R.ReduceRemoveApplicationWizardUploadedDocumentAction(Empty, new(DocumentSlot)), Is.SameAs(Empty),
                "nothing to remove keeps the state");
        });
    }

    [Test]
    public void SetCustomFieldValue_ReplacesTheField_WithoutMutatingThePreviousState()
    {
        var first = new ApplicationWizardCustomFieldValue(FieldId, CustomFieldType.ShortText, StringValue: "M");
        var second = first with { StringValue = "L" };
        var before = R.ReduceSetApplicationWizardCustomFieldValueAction(Empty, new(first));

        var after = R.ReduceSetApplicationWizardCustomFieldValueAction(before, new(second));

        Assert.Multiple(() =>
        {
            Assert.That(after.CustomFieldValues, Is.EqualTo(new Dictionary<Guid, ApplicationWizardCustomFieldValue> { [FieldId] = second }));
            Assert.That(before.CustomFieldValues, Is.EqualTo(new Dictionary<Guid, ApplicationWizardCustomFieldValue> { [FieldId] = first }));
        });
    }

    [Test]
    public void RemoveCustomFieldValue_RemovesIt_WithoutMutatingThePreviousState()
    {
        var before = R.ReduceSetApplicationWizardCustomFieldValueAction(Empty, new(new ApplicationWizardCustomFieldValue(FieldId, CustomFieldType.Checkbox, BoolValue: true)));

        var after = R.ReduceRemoveApplicationWizardCustomFieldValueAction(before, new(FieldId));

        Assert.Multiple(() =>
        {
            Assert.That(after.CustomFieldValues, Is.Empty);
            Assert.That(before.CustomFieldValues.Keys, Is.EqualTo(new[] { FieldId }));
        });
    }

    [Test]
    public void RemoveCustomFieldValue_UnknownField_ReturnsTheSameState()
    {
        var state = R.ReduceSetApplicationWizardCustomFieldValueAction(Empty, new(new ApplicationWizardCustomFieldValue(FieldId, CustomFieldType.ShortText, StringValue: "M")));

        Assert.That(R.ReduceRemoveApplicationWizardCustomFieldValueAction(state, new(Guid.NewGuid())), Is.SameAs(state));
    }

    // ===== Errors and reset =====

    [Test]
    public void ClearValidationErrors_ClearsOnlyTheErrors()
    {
        var result = R.ReduceClearApplicationWizardValidationErrorsAction(WithSecondGuardian with { ValidationErrors = Errors });

        Assert.Multiple(() =>
        {
            Assert.That(result.ValidationErrors, Is.Empty);
            Assert.That(result with { ValidationErrors = WithSecondGuardian.ValidationErrors }, Is.EqualTo(WithSecondGuardian));
        });
    }

    [Test]
    public void Reset_StartsAnEmptyWizard()
    {
        var filled = WithSecondGuardian with { CurrentStep = 4, FirstName = "Šárka", BirthNumber = "150314/1234", DataProcessingConsent = true, ValidationErrors = Errors };

        var result = R.ReduceResetApplicationWizardAction(filled);

        Assert.Multiple(() =>
        {
            Assert.That(result.UploadedDocuments, Is.Empty);
            Assert.That(result.CustomFieldValues, Is.Empty);
            Assert.That(result.ValidationErrors, Is.Empty);
            Assert.That(result, Is.EqualTo(Empty with
            {
                UploadedDocuments = result.UploadedDocuments, CustomFieldValues = result.CustomFieldValues, ValidationErrors = result.ValidationErrors
            }));
        });
    }
}
