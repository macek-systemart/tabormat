using NUnit.Framework;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;

namespace Tabormat.Frontend.Tests.Store.ApplicationWizard;

/// <summary>
/// The rules of the application wizard's steps without rendering (audit A4). The tests named after the „Další“ button
/// were bUnit tests of the page that only checked which errors „Další“ dispatched; they moved here with their names and
/// assertions (the dispatched errors are the validator's result). The page's tests keep one „Další“ → errors test per
/// step and everything the parent sees.
/// </summary>
[TestFixture]
public class ApplicationWizardValidatorTests
{
    // The day the bUnit tests' clock shows in Prague (TestClock).
    private static readonly DateOnly Today = CalendarDate.TodayDate(TestClock.InPrague());

    private static Dictionary<string, string> Child(ApplicationWizardState state, CampDetailResponse? camp = null)
        => ApplicationWizardValidator.ValidateChild(state, camp ?? CreateCamp(), Today);

    // --- Údaje o dítěti ---------------------------------------------------------------------------------------------

    [Test]
    public void Child_ValidState_HasNoErrors()
    {
        Assert.That(Child(CreateValidState()), Is.Empty);
    }

    [Test]
    public void NextButton_ShowsValidationError_WhenDateOfBirthIsNotInPast()
    {
        var errors = Child(CreateValidState(s => s with
        {
            DateOfBirth = TestClock.Today
        }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors["DateOfBirth"], Does.Contain("minulosti"));
    }

    [Test]
    public void NextButton_ShowsValidationError_WhenChildIsTooYoungForCamp()
    {
        var errors = Child(CreateValidState(s => s with
        {
            DateOfBirth = new DateOnly(2021, 12, 1)
        }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors["DateOfBirth"], Does.Contain("minimální věk"));
    }

    [Test]
    public void NextButton_ShowsValidationError_WhenChildIsTooOldForCamp()
    {
        var errors = Child(CreateValidState(s => s with
        {
            DateOfBirth = new DateOnly(2000, 1, 1)
        }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors["DateOfBirth"], Does.Contain("maximální věk"));
    }

    [Test]
    public void Child_AgeIsCountedOnTheCampsStartDay()
    {
        // The camp starts on 1. 7. 2026 and takes children of 7 to 15: a child born on 1. 7. 2019 is 7 that day.
        var camp = CreateCamp(c => c.RequireBirthNumber = false);
        Assert.That(Child(CreateValidState(s => s with { DateOfBirth = new DateOnly(2019, 7, 1), BirthNumber = null }), camp), Is.Empty);
        Assert.That(Child(CreateValidState(s => s with { DateOfBirth = new DateOnly(2019, 7, 2), BirthNumber = null }), camp)["DateOfBirth"],
            Does.Contain("minimální věk"));
    }

    [Test]
    public void NextButton_ShowsValidationError_WhenBirthNumberIsInvalid()
    {
        var errors = Child(CreateValidState(s => s with { BirthNumber = "ABCD" }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.ContainsKey("BirthNumber"), Is.True);
        Assert.That(errors["BirthNumber"], Does.Contain("neplatný formát"));
    }

    [Test]
    public void NextButton_ShowsValidationError_WhenBirthNumberHasInvalidChecksum()
    {
        // 1405101234 % 11 != 0, so checksum fails
        var errors = Child(CreateValidState(s => s with { BirthNumber = "140510/1234" }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.ContainsKey("BirthNumber"), Is.True);
        Assert.That(errors["BirthNumber"], Does.Contain("kontrolní součet"));
    }

    [Test]
    public void NextButton_ShowsValidationError_WhenBirthNumberHasInvalidMonth()
    {
        // Month 13 is invalid (not female +50 either)
        var errors = Child(CreateValidState(s => s with { BirthNumber = "141310/1234" }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.ContainsKey("BirthNumber"), Is.True);
        Assert.That(errors["BirthNumber"], Does.Contain("neplatný měsíc"));
    }

    [Test]
    public void NextButton_ShowsValidationError_WhenBirthNumberHasInvalidDay()
    {
        // Day 00 is invalid
        var errors = Child(CreateValidState(s => s with { BirthNumber = "140500/1234" }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.ContainsKey("BirthNumber"), Is.True);
        Assert.That(errors["BirthNumber"], Does.Contain("neplatný den"));
    }

    // Audit P7: only "day <= 31" was checked, so 31. 2. passed the form (and the API), left the date of birth empty and
    // editable and the organizer saw a birth number with an unrelated date of birth.
    [TestCase("150231/0000", Description = "31. 2. 2015, the audit's example")]
    [TestCase("900229/0000", Description = "29. 2. 1990, not a leap year")]
    [TestCase("900431/0000", Description = "31. 4.")]
    public void NextButton_ShowsValidationError_WhenBirthNumberHasADayThatDoesNotExistInThatMonth(string birthNumber)
    {
        var errors = Child(CreateValidState(s => s with { BirthNumber = birthNumber }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors["BirthNumber"], Does.Contain("neplatný den"));
    }

    [TestCase("102315/1008")] // boy born 2010, month 23 = March + 20
    [TestCase("127504/1009")] // girl born 2012, month 75 = May + 70
    public void NextButton_PassesValidation_WhenBirthNumberUsesMonthPlus20Or70(string birthNumber)
    {
        // Regression (domain#23): valid birth numbers issued since 2004 with month +20/+70 were rejected
        var errors = Child(CreateValidState(s => s with { BirthNumber = birthNumber }));

        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void NextButton_ShowsInvalidMonth_WhenMonthPlus20BeforeYear2004()
    {
        // 952315/1000 has a valid checksum, but the +20 month offset exists only for children born since 2004
        var errors = Child(CreateValidState(s => s with { BirthNumber = "952315/1000" }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors["BirthNumber"], Does.Contain("neplatný měsíc"));
    }

    [Test]
    public void NextButton_PassesValidation_WhenFemaleBirthNumberWithMonth50Plus()
    {
        // Female: month 56 = June, 9556011003 % 11 == 0
        var errors = Child(CreateValidState(s => s with { BirthNumber = "955601/1003" }));

        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void Step1_BirthNumberRequired_ForCzNationality_WhenRequireBirthNumberTrue()
    {
        var errors = Child(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = null }),
            CreateCamp(c => c.RequireBirthNumber = true));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.ContainsKey("BirthNumber"), Is.True);
        Assert.That(errors["BirthNumber"], Does.Contain("povinné"));
    }

    [Test]
    public void Step1_BirthNumberRequired_OnlyForCzNationality()
    {
        var errors = Child(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = null }),
            CreateCamp(c => c.RequireBirthNumber = true));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.ContainsKey("BirthNumber"), Is.True);
        Assert.That(errors["BirthNumber"], Is.EqualTo("Rodné číslo je povinné pro české státní občanství"));
        Assert.That(errors["BirthNumber"], Does.Not.Contain("slovenskou"));
    }

    [Test]
    public void Child_BirthNumberOfACampWithoutIt_IsNotChecked()
    {
        // The field is hidden, so a stale value (from before the organizer turned it off) cannot block the step.
        var errors = Child(CreateValidState(s => s with { BirthNumber = "ABCD" }), CreateCamp(c => c.RequireBirthNumber = false));

        Assert.That(errors, Is.Empty);
    }

    [TestCase("")]
    [TestCase("  ")]
    public void Step1_CitizenshipMissing_IsRequired(string nationality)
    {
        var errors = Child(CreateValidState(s => s with { Nationality = nationality }));

        Assert.That(errors["Nationality"], Is.EqualTo("Státní občanství je povinné"));
    }

    // The select offers every ISO country (D-055); a chosen code needs no further check in the wizard (the server keeps
    // its two-letter rule).
    [TestCase("SK")]
    [TestCase("US")]
    [TestCase("FR")]
    public void Step1_AnyCountryOfTheSelect_HasNoCitizenshipError(string code)
    {
        var errors = Child(CreateValidState(s => s with { Nationality = code, BirthNumber = null }), CreateCamp(c => c.RequireBirthNumber = true));

        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void Child_NamesShorterThanTwoCharacters_AndLongHealthRestrictions_AreRefused()
    {
        var errors = Child(CreateValidState(s => s with { FirstName = "J", LastName = "N", HealthRestrictions = new string('a', 1001) }));

        Assert.That(errors["FirstName"], Is.EqualTo("Jméno musí mít alespoň 2 znaky"));
        Assert.That(errors["LastName"], Is.EqualTo("Příjmení musí mít alespoň 2 znaky"));
        Assert.That(errors["HealthRestrictions"], Is.EqualTo("Zdravotní omezení může mít maximálně 1000 znaků"));
    }

    [TestCase("140510/1234", "Rodné číslo nemá platný kontrolní součet (není dělitelné 11)")]
    [TestCase("140510 / 1005", null, Description = "spaces are ignored")]
    [TestCase("1405101005", null, Description = "without the slash")]
    public void BirthNumberError_UsesTheSharedRules(string birthNumber, string? expected)
    {
        Assert.That(ApplicationWizardValidator.BirthNumberError(birthNumber), Is.EqualTo(expected));
    }

    // --- Zákonní zástupci -------------------------------------------------------------------------------------------

    [Test]
    public void Guardians_ValidState_HasNoErrors()
    {
        Assert.That(ApplicationWizardValidator.ValidateGuardians(CreateReviewReadyState()), Is.Empty);
    }

    [Test]
    public void Step2_NextButton_ShowsValidationError_WhenPrimaryEmailInvalid()
    {
        var errors = ApplicationWizardValidator.ValidateGuardians(CreateValidState(s => s with
        {
            CurrentStep = 1,
            PrimaryGuardianEmail = "invalid-email"
        }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors["PrimaryGuardianEmail"], Does.Contain("platný formát"));
    }

    // Audit A4: the wizard checked the e-mail with MailAddress and let "a@b" through; the API wants a top-level domain
    // and refused it only after "Odeslat". The wizard applies the server's rule (ContactRules in Shared).
    [TestCase("petr@b")]
    [TestCase("petr.novak@example")]
    public void Step2_NextButton_RejectsAnEmailTheServerRefuses(string email)
    {
        var errors = ApplicationWizardValidator.ValidateGuardians(CreateValidState(s => s with
        {
            CurrentStep = 1,
            HasSecondaryGuardian = true,
            SecondaryGuardianFirstName = "Petr",
            SecondaryGuardianLastName = "Novák",
            SecondaryGuardianRelationship = Relationship.Father,
            SecondaryGuardianEmail = email,
            SecondaryGuardianPhone = "+420 608 222 333"
        }));

        Assert.That(errors.Keys, Is.EquivalentTo(new[] { "SecondaryGuardianEmail" }));
        Assert.That(errors["SecondaryGuardianEmail"], Is.EqualTo("E-mail nemá platný formát"));
    }

    [Test]
    public void Step2_NextButton_ShowsValidationError_WhenPrimaryPhoneInvalid()
    {
        var errors = ApplicationWizardValidator.ValidateGuardians(CreateValidState(s => s with
        {
            CurrentStep = 1,
            PrimaryGuardianPhone = "ABC123"
        }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors["PrimaryGuardianPhone"], Does.Contain("neplatné znaky"));
    }

    [TestCase("777 123 456", null)]
    [TestCase("+420 777 123 456", null)]
    [TestCase("12345678", "Telefonní číslo je příliš krátké")]
    [TestCase("+1234567890123456", "Telefonní číslo je příliš dlouhé")]
    [TestCase("1234567890", "Telefon bez předvolby musí mít 9 číslic")]
    public void Guardians_PhoneFollowsTheServersRule_WithTheWizardsMessages(string phone, string? expected)
    {
        var errors = ApplicationWizardValidator.ValidateGuardians(CreateValidState(s => s with { PrimaryGuardianPhone = phone }));

        Assert.That(errors.GetValueOrDefault("PrimaryGuardianPhone"), Is.EqualTo(expected));
    }

    [Test]
    public void Step2_NextButton_ShowsValidationErrors_WhenSecondaryEnabledAndFieldsMissing()
    {
        var errors = ApplicationWizardValidator.ValidateGuardians(CreateValidState(s => s with
        {
            CurrentStep = 1,
            HasSecondaryGuardian = true,
            SecondaryGuardianFirstName = null,
            SecondaryGuardianLastName = null,
            SecondaryGuardianRelationship = null,
            SecondaryGuardianEmail = null,
            SecondaryGuardianPhone = null
        }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.ContainsKey("SecondaryGuardianFirstName"), Is.True);
        Assert.That(errors.ContainsKey("SecondaryGuardianLastName"), Is.True);
        Assert.That(errors.ContainsKey("SecondaryGuardianRelationship"), Is.True);
        Assert.That(errors.ContainsKey("SecondaryGuardianEmail"), Is.True);
        Assert.That(errors.ContainsKey("SecondaryGuardianPhone"), Is.True);
    }

    [Test]
    public void Guardians_LongNamesAndAddress_AreRefused()
    {
        var errors = ApplicationWizardValidator.ValidateGuardians(CreateValidState(s => s with
        {
            PrimaryGuardianFirstName = new string('a', 51),
            PrimaryGuardianLastName = new string('b', 51),
            PrimaryGuardianAddress = new string('c', 201)
        }));

        Assert.That(errors["PrimaryGuardianFirstName"], Is.EqualTo("Jméno může mít maximálně 50 znaků"));
        Assert.That(errors["PrimaryGuardianLastName"], Is.EqualTo("Příjmení může mít maximálně 50 znaků"));
        Assert.That(errors["PrimaryGuardianAddress"], Is.EqualTo("Adresa může mít maximálně 200 znaků"));
    }

    // --- Souhlasy ---------------------------------------------------------------------------------------------------

    [Test]
    public void Consents_NothingConfirmed_NamesEveryRequiredConsent()
    {
        var errors = ApplicationWizardValidator.ValidateConsents(
            CreateValidState(s => s with { OrganizerPrivacyPolicyContent = "Zásady." }),
            CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Podmínky."; }));

        Assert.That(errors.Keys, Is.EquivalentTo(new[]
        {
            "DataProcessingConsent", "CampTermsConsent", "OrganizerPrivacyPolicyConsent"
        }));
        Assert.That(errors["CampTermsConsent"], Is.EqualTo("Pro pokračování musíte souhlasit s podmínkami tábora"));
        Assert.That(errors["DataProcessingConsent"], Is.EqualTo("Pro pokračování potvrďte tento souhlas"), "the label is the organizer's own text");
        Assert.That(errors["OrganizerPrivacyPolicyConsent"], Is.EqualTo("Pro pokračování potvrďte tento souhlas"));
    }

    // Without the organizer's texts there is nothing to confirm: the step names that, not the boxes it cannot show.
    [Test]
    public void Consents_WithoutTheOrganizersTexts_SayTheApplicationCannotBeSent()
    {
        var errors = ApplicationWizardValidator.ValidateConsents(
            CreateValidState(s => s with { OrganizerPrivacyPolicyContent = "Zásady.", DataProcessingText = null, PrivacyPolicyConsentText = null }),
            CreateCamp());

        Assert.That(errors, Is.EqualTo(new Dictionary<string, string>
        {
            ["ConsentTexts"] = "Pořadatel zatím nevyplnil texty souhlasů, přihlášku proto nelze odeslat."
        }));
    }

    [Test]
    public void Step4_Validation_RequiresCampTerms_WhenTermsEnabled()
    {
        var errors = ApplicationWizardValidator.ValidateConsents(
            CreateValidState(s => s with
            {
                CurrentStep = 3,
                DataProcessingConsent = true,
                CampTermsConsent = false
            }),
            CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Podmínky."; }));

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.ContainsKey("CampTermsConsent"), Is.True);
    }

    [Test]
    public void Consents_TermsWithoutText_AreNotAsked()
    {
        var errors = ApplicationWizardValidator.ValidateConsents(
            CreateValidState(s => s with { DataProcessingConsent = true }),
            CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "  "; }));

        Assert.That(errors, Is.Empty);
    }

    // --- Dokumenty --------------------------------------------------------------------------------------------------

    [Test]
    public void ValidateStep5_BlocksNext_WhenRequiredDocumentNotUploaded()
    {
        var errors = ApplicationWizardValidator.ValidateDocuments(CreateValidState(s => s with { CurrentStep = 4 }), RequiredDocuments());

        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.Any(e => e.Key.Contains(ConsentDocumentId.ToString())), Is.True);
        Assert.That(errors.Any(e => e.Value.Contains("povinný")), Is.True);
    }

    // B-056: completing a submitted application, a required document the organizer rejected is missing, as on the
    // server; a rejected optional one does not block.
    [Test]
    public void Documents_ARejectedRequiredDocument_MustBeUploadedAgain()
    {
        var state = CreateReviewReadyState(s => s with
        {
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.Rejected, DateTime.UtcNow, "Chybí podpis."),
                [InsuranceCardDocumentId] = new(InsuranceCardDocumentId, Guid.NewGuid(), "karta.png", ApplicationDocumentStatus.Rejected, DateTime.UtcNow),
            },
        });

        var errors = ApplicationWizardValidator.ValidateDocuments(state, RequiredDocuments());

        Assert.That(errors, Is.EqualTo(new Dictionary<string, string>
        {
            [$"Document_{ConsentDocumentId}"] = "Dokument „Souhlas zákonného zástupce“ pořadatel zamítl, nahrajte ho znovu.",
        }));
    }

    [Test]
    public void Documents_OnlyTheRequiredOnes_MustBeUploaded()
    {
        var errors = ApplicationWizardValidator.ValidateDocuments(CreateReviewReadyState(), RequiredDocuments());

        Assert.That(errors, Is.Empty, "the optional insurance card is not uploaded");
    }

    // --- Doplňující údaje -------------------------------------------------------------------------------------------

    [Test]
    public void CustomFields_ReviewReadyAnswers_HaveNoErrors()
    {
        Assert.That(ApplicationWizardValidator.ValidateCustomFields(CreateReviewReadyState(), CustomFields(), new Dictionary<Guid, string>()),
            Is.Empty);
    }

    [Test]
    public void CustomFields_NoAnswers_ReportEveryRequiredField()
    {
        var errors = ApplicationWizardValidator.ValidateCustomFields(CreateValidState(), CustomFields(), new Dictionary<Guid, string>());

        Assert.That(errors.Keys, Is.EquivalentTo(new[] { ShortTextFieldId, NumberFieldId, DateFieldId, SelectFieldId, MultiSelectFieldId, CheckboxFieldId, FileFieldId }
            .Select(ApplicationWizardCustomFields.ValidationKey)));
        Assert.That(errors[ApplicationWizardCustomFields.ValidationKey(CheckboxFieldId)], Is.EqualTo("Pole „Souhlas s noční hrou“ musíte potvrdit"));
        Assert.That(errors[ApplicationWizardCustomFields.ValidationKey(FileFieldId)], Is.EqualTo("Nahrajte soubor pro pole „Potvrzení o bezinfekčnosti“"));
    }

    [Test]
    public void CustomFields_EachTypesOwnRules()
    {
        var state = CreateReviewReadyState(s => s with
        {
            CustomFieldValues = new Dictionary<Guid, ApplicationWizardCustomFieldValue>(s.CustomFieldValues)
            {
                [ShortTextFieldId] = new(ShortTextFieldId, CustomFieldType.ShortText, StringValue: new string('x', 31)),
                [NumberFieldId] = new(NumberFieldId, CustomFieldType.Number, NumberValue: 6),
                [DateFieldId] = new(DateFieldId, CustomFieldType.Date, DateValue: new DateOnly(2025, 12, 31)),
                [SelectFieldId] = new(SelectFieldId, CustomFieldType.Select, StringValue: "meat"),
                [MultiSelectFieldId] = new(MultiSelectFieldId, CustomFieldType.MultiSelect, MultiSelectValues: ["swim", "dance"]),
                [FileFieldId] = new(FileFieldId, CustomFieldType.File, FileName: "potvrzeni.docx")
            }
        });

        var errors = ApplicationWizardValidator.ValidateCustomFields(state, CustomFields(), new Dictionary<Guid, string>());

        Assert.That(errors[ApplicationWizardCustomFields.ValidationKey(ShortTextFieldId)], Is.EqualTo("Pole „Přezdívka dítěte“ může mít maximálně 30 znaků"));
        Assert.That(errors[ApplicationWizardCustomFields.ValidationKey(NumberFieldId)], Is.EqualTo("Pole „Počet předchozích účastí“ může být maximálně 5"));
        Assert.That(errors[ApplicationWizardCustomFields.ValidationKey(DateFieldId)], Is.EqualTo("Pole „Datum poslední lékařské prohlídky“ musí být od 01.01.2026"));
        Assert.That(errors[ApplicationWizardCustomFields.ValidationKey(SelectFieldId)], Is.EqualTo("Pole „Preferovaná strava“ obsahuje neplatnou hodnotu"));
        Assert.That(errors[ApplicationWizardCustomFields.ValidationKey(MultiSelectFieldId)], Is.EqualTo("Pole „Oblíbené aktivity“ obsahuje neplatnou hodnotu"));
        Assert.That(errors[ApplicationWizardCustomFields.ValidationKey(FileFieldId)], Is.EqualTo("Soubor v poli „Potvrzení o bezinfekčnosti“ má nepodporovaný typ"));
    }

    [Test]
    public void CustomFields_TextRegex_IsChecked_AndABrokenRegexIsIgnored()
    {
        var field = new CustomFieldResponse { Id = ShortTextFieldId, FieldType = CustomFieldType.ShortText, Label = "PSČ", ValidationRegex = @"^\d{3} ?\d{2}$" };
        var broken = new CustomFieldResponse { Id = LongTextFieldId, FieldType = CustomFieldType.LongText, Label = "Poznámka", ValidationRegex = "([" };
        var state = CreateValidState(s => s with
        {
            CustomFieldValues = new Dictionary<Guid, ApplicationWizardCustomFieldValue>
            {
                [ShortTextFieldId] = new(ShortTextFieldId, CustomFieldType.ShortText, StringValue: "ABC"),
                [LongTextFieldId] = new(LongTextFieldId, CustomFieldType.LongText, StringValue: "cokoli")
            }
        });

        var errors = ApplicationWizardValidator.ValidateCustomFields(state, [field, broken], new Dictionary<Guid, string>());

        Assert.That(errors, Is.EqualTo(new Dictionary<string, string>
        {
            [ApplicationWizardCustomFields.ValidationKey(ShortTextFieldId)] = "Pole „PSČ“ má neplatný formát"
        }));
    }

    [Test]
    public void CustomFields_AFileThatCouldNotBeRead_IsItsFieldsError()
    {
        var errors = ApplicationWizardValidator.ValidateCustomFields(CreateReviewReadyState(), CustomFields(),
            new Dictionary<Guid, string> { [FileFieldId] = "Soubor překračuje maximální povolenou velikost." });

        Assert.That(errors, Is.EqualTo(new Dictionary<string, string>
        {
            [ApplicationWizardCustomFields.ValidationKey(FileFieldId)] = "Soubor překračuje maximální povolenou velikost."
        }));
    }
}
