using ApplicationWizardSteps = Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardSteps;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// The synthetic camp, child, guardians, required documents and custom fields of the application wizard's tests (bUnit
/// tests of the page and its steps, unit tests of its validator).
/// </summary>
public static class ApplicationWizardTestData
{
    public static readonly Guid TestCampId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid VzpId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    public static readonly Guid OzpId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    public static readonly Guid ConsentDocumentId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    public static readonly Guid InsuranceCardDocumentId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    public static readonly Guid ShortTextFieldId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid LongTextFieldId = Guid.Parse("22222222-1111-1111-1111-111111111111");
    public static readonly Guid NumberFieldId = Guid.Parse("33333333-1111-1111-1111-111111111111");
    public static readonly Guid DateFieldId = Guid.Parse("44444444-1111-1111-1111-111111111111");
    public static readonly Guid SelectFieldId = Guid.Parse("55555555-1111-1111-1111-111111111111");
    public static readonly Guid MultiSelectFieldId = Guid.Parse("66666666-1111-1111-1111-111111111111");
    public static readonly Guid CheckboxFieldId = Guid.Parse("77777777-1111-1111-1111-111111111111");
    public static readonly Guid FileFieldId = Guid.Parse("88888888-1111-1111-1111-111111111111");

    /// <summary>The organizer's own consent texts the boxes of the consents step carry (obviously invented; Tabormat ships no wording).</summary>
    public const string DataProcessingText = "Ukázkový text souhlasu se zpracováním (bUnit) – není právní vzor.";

    public const string PrivacyPolicyConsentText = "Ukázkový text potvrzení zásad (bUnit) – není právní vzor.";

    public static readonly ConsentDefinition Processing = new(ConsentKeys.DataProcessing, ApplicationFieldMode.Required,
        "Zpracování osobních údajů", DataProcessingText, DataProcessingText, 1);
    public static readonly ConsentDefinition Policy = new(ConsentKeys.PrivacyPolicy, ApplicationFieldMode.Required,
        "Zásady pořadatele", PrivacyPolicyConsentText, "Zásady zpracování osobních údajů pořadatele.", 1, 3);
    public static readonly ConsentDefinition Terms = new(ConsentKeys.Terms, ApplicationFieldMode.Required,
        "Podmínky účasti", "Souhlasím s podmínkami tábora.", "Plné znění podmínek tábora.", 2);
    public static readonly ConsentDefinition Cancellation = new(Guid.NewGuid().ToString(), ApplicationFieldMode.Optional,
        "Storno podmínky", "Souhlasím se stornem.", "Ukázkové storno podmínky.", 4);

    public static CampPrivacyInfoResponse ConsentInfo(params ConsentDefinition[] definitions) => new()
    {
        ConsentFingerprint = Guid.NewGuid().ToString(), Definitions = definitions.ToList()
    };
    public static CampDetailResponse CreateCamp(Action<CampDetailResponse>? customize = null)
    {
        var camp = new CampDetailResponse
        {
            Id = TestCampId,
            Name = "Letní dobrodružství",
            StartDate = new DateTime(2026, 7, 1),
            EndDate = new DateTime(2026, 7, 14),
            Capacity = 30,
            Price = 4500m,
            Currency = "CZK",
            MinAge = 7,
            MaxAge = 15,
            IsRegistrationOpen = true
        };

        customize?.Invoke(camp);
        return camp;
    }

    /// <summary>The fields of a camp without settings.</summary>
    public static readonly ApplicationFieldModes Defaults = ApplicationFieldModes.FromResponse(null);

    /// <summary>The camp's field settings (<c>FieldSettings</c>) with the given modes; a field left out keeps its default.</summary>
    public static Dictionary<string, ApplicationFieldMode> Modes(params (string Key, ApplicationFieldMode Mode)[] modes)
        => modes.ToDictionary(m => m.Key, m => m.Mode);

    /// <summary>Every field the organizer may change in one mode.</summary>
    public static Dictionary<string, ApplicationFieldMode> AllFields(ApplicationFieldMode mode)
        => ApplicationFieldCatalog.All.Where(f => !f.IsLocked).ToDictionary(f => f.Key, _ => mode);

    public static ApplicationWizardState CreateValidState(Func<ApplicationWizardState, ApplicationWizardState>? mutate = null)
    {
        var state = new ApplicationWizardState
        {
            CurrentStep = 0,
            FirstName = "Jan",
            LastName = "Novák",
            DateOfBirth = new DateOnly(2014, 5, 10),
            Gender = Gender.Male,
            BirthNumber = "140510/1005",
            HealthInsuranceCompanyId = VzpId,
            HealthRestrictions = "Bez omezení",
            PrimaryGuardianFirstName = "Jana",
            PrimaryGuardianLastName = "Nováková",
            PrimaryGuardianRelationship = Relationship.Mother,
            PrimaryGuardianEmail = "jana.novakova@example.cz",
            PrimaryGuardianPhone = "+420 777 888 999",
            PrimaryGuardianAddress = "U Lesa 12, Praha",
            ParentNote = null
        };

        return mutate?.Invoke(state) ?? state;
    }

    public static ApplicationWizardState CreateReviewReadyState(Func<ApplicationWizardState, ApplicationWizardState>? mutate = null)
    {
        var state = CreateValidState(s => s with
        {
            CurrentStep = ApplicationWizardSteps.Review,
            AcceptedConsents = [ConsentKeys.DataProcessing, ConsentKeys.Terms],
            ParentNote = "Bez doplňujících poznámek.",
            HasSecondaryGuardian = true,
            SecondaryGuardianFirstName = "Petr",
            SecondaryGuardianLastName = "Novák",
            SecondaryGuardianRelationship = Relationship.Father,
            SecondaryGuardianEmail = "petr.novak@example.cz",
            SecondaryGuardianPhone = "+420 608 222 333",
            SecondaryGuardianAddress = "Nádražní 25",
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(
                    RequiredDocumentId: ConsentDocumentId,
                    DocumentId: Guid.Parse("12121212-1212-1212-1212-121212121212"),
                    FileName: "souhlas.pdf",
                    Status: ApplicationDocumentStatus.PendingReview,
                    UploadedAt: new DateTime(2026, 2, 13, 12, 0, 0, DateTimeKind.Utc))
            },
            CustomFieldValues = new Dictionary<Guid, ApplicationWizardCustomFieldValue>
            {
                [ShortTextFieldId] = new(ShortTextFieldId, CustomFieldType.ShortText, StringValue: "Honza"),
                [LongTextFieldId] = new(LongTextFieldId, CustomFieldType.LongText, StringValue: "Informace pro vedoucí."),
                [NumberFieldId] = new(NumberFieldId, CustomFieldType.Number, NumberValue: 2),
                [DateFieldId] = new(DateFieldId, CustomFieldType.Date, DateValue: new DateOnly(2026, 5, 3)),
                [SelectFieldId] = new(SelectFieldId, CustomFieldType.Select, StringValue: "vegetarian"),
                [MultiSelectFieldId] = new(MultiSelectFieldId, CustomFieldType.MultiSelect, MultiSelectValues: ["swim", "hike"]),
                [CheckboxFieldId] = new(CheckboxFieldId, CustomFieldType.Checkbox, BoolValue: true),
                [FileFieldId] = new(FileFieldId, CustomFieldType.File, FileName: "bezinfekcnost.pdf", StringValue: "bezinfekcnost.pdf")
            }
        });

        return mutate?.Invoke(state) ?? state;
    }

    /// <summary>The camp's documents: a required consent and an optional insurance card.</summary>
    public static List<RequiredDocumentResponse> RequiredDocuments() => new()
    {
        new()
        {
            Id = ConsentDocumentId,
            CampId = TestCampId,
            Name = "Souhlas zákonného zástupce",
            Description = "Podepsaný souhlas s účastí dítěte.",
            SubmissionRequired = true,
            AllowedFileTypes = ["pdf", "jpg"]
        },
        new()
        {
            Id = InsuranceCardDocumentId,
            CampId = TestCampId,
            Name = "Kopie kartičky pojištěnce",
            Description = "Kopie přední strany kartičky pojištěnce.",
            SubmissionRequired = false,
            AllowedFileTypes = ["png", "jpg", "pdf"]
        }
    };

    /// <summary>The camp's custom fields, one of each type.</summary>
    public static List<CustomFieldResponse> CustomFields() => new()
    {
        new()
        {
            Id = ShortTextFieldId,
            CampId = TestCampId,
            FieldType = CustomFieldType.ShortText,
            Label = "Přezdívka dítěte",
            Description = "Zkrácené oslovení během tábora.",
            IsRequired = true,
            SortOrder = 1,
            ValidationMinLength = 2,
            ValidationMaxLength = 30
        },
        new()
        {
            Id = LongTextFieldId,
            CampId = TestCampId,
            FieldType = CustomFieldType.LongText,
            Label = "Doplňující informace",
            Description = "Další informace pro vedoucí.",
            IsRequired = false,
            SortOrder = 2,
            ValidationMaxLength = 500
        },
        new()
        {
            Id = NumberFieldId,
            CampId = TestCampId,
            FieldType = CustomFieldType.Number,
            Label = "Počet předchozích účastí",
            IsRequired = true,
            SortOrder = 3,
            ValidationMinValue = 1,
            ValidationMaxValue = 5
        },
        new()
        {
            Id = DateFieldId,
            CampId = TestCampId,
            FieldType = CustomFieldType.Date,
            Label = "Datum poslední lékařské prohlídky",
            IsRequired = true,
            SortOrder = 4,
            ValidationMinDate = new DateTime(2026, 1, 1),
            ValidationMaxDate = new DateTime(2026, 8, 31)
        },
        new()
        {
            Id = SelectFieldId,
            CampId = TestCampId,
            FieldType = CustomFieldType.Select,
            Label = "Preferovaná strava",
            IsRequired = true,
            SortOrder = 5,
            Options =
            [
                new CustomFieldOptionResponse
                {
                    Id = Guid.Parse("99999999-1111-1111-1111-111111111111"),
                    Value = "vegetarian",
                    Label = "Vegetariánská strava",
                    SortOrder = 1,
                    IsActive = true
                },
                new CustomFieldOptionResponse
                {
                    Id = Guid.Parse("99999999-2222-1111-1111-111111111111"),
                    Value = "glutenfree",
                    Label = "Bezlepková strava",
                    SortOrder = 2,
                    IsActive = true
                }
            ]
        },
        new()
        {
            Id = MultiSelectFieldId,
            CampId = TestCampId,
            FieldType = CustomFieldType.MultiSelect,
            Label = "Oblíbené aktivity",
            IsRequired = true,
            SortOrder = 6,
            ValidationMaxSelectCount = 2,
            Options =
            [
                new CustomFieldOptionResponse
                {
                    Id = Guid.Parse("99999999-3333-1111-1111-111111111111"),
                    Value = "swim",
                    Label = "Plavání",
                    SortOrder = 1,
                    IsActive = true
                },
                new CustomFieldOptionResponse
                {
                    Id = Guid.Parse("99999999-4444-1111-1111-111111111111"),
                    Value = "hike",
                    Label = "Turistika",
                    SortOrder = 2,
                    IsActive = true
                },
                new CustomFieldOptionResponse
                {
                    Id = Guid.Parse("99999999-5555-1111-1111-111111111111"),
                    Value = "creative",
                    Label = "Tvořivé dílny",
                    SortOrder = 3,
                    IsActive = true
                }
            ]
        },
        new()
        {
            Id = CheckboxFieldId,
            CampId = TestCampId,
            FieldType = CustomFieldType.Checkbox,
            Label = "Souhlas s noční hrou",
            IsRequired = true,
            SortOrder = 7
        },
        new()
        {
            Id = FileFieldId,
            CampId = TestCampId,
            FieldType = CustomFieldType.File,
            Label = "Potvrzení o bezinfekčnosti",
            IsRequired = true,
            SortOrder = 8,
            ValidationAllowedFileTypes = ["pdf", "jpg"],
            ValidationMaxFileSizeMB = 3
        }
    };
}
