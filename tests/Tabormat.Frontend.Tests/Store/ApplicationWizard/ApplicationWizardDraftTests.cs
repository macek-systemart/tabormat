using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;

namespace Tabormat.Frontend.Tests.Store.ApplicationWizard;

/// <summary>B-023: which draft the wizard continues and how what the server holds of it goes back into the store.</summary>
[TestFixture]
public class ApplicationWizardDraftTests
{
    private static readonly Guid DraftId = Guid.Parse("d1d1d1d1-0000-0000-0000-000000000001");

    private static ParentApplicationListItemResponse Item(Guid id, ApplicationStatus status, DateTime? submittedAt) =>
        new() { ApplicationId = id, CampId = TestCampId, Status = status, SubmittedAt = submittedAt };

    // ===== Pick =====

    [Test]
    public void Pick_TheNewestOpenDraft_SkipsSubmittedAndCancelledOnes()
    {
        var newestDraft = Guid.NewGuid();
        var applications = new[]
        {
            Item(Guid.NewGuid(), ApplicationStatus.New, new DateTime(2026, 5, 2, 8, 0, 0, DateTimeKind.Utc)),
            Item(Guid.NewGuid(), ApplicationStatus.Cancelled, null),
            Item(newestDraft, ApplicationStatus.New, null),
            Item(Guid.NewGuid(), ApplicationStatus.New, null),
        };

        Assert.That(ApplicationWizardDraft.Pick(applications, preferredId: null)!.ApplicationId, Is.EqualTo(newestDraft));
    }

    [Test]
    public void Pick_TheDraftAskedFor_WhenItIsOpen()
    {
        var older = Guid.NewGuid();
        var applications = new[] { Item(Guid.NewGuid(), ApplicationStatus.New, null), Item(older, ApplicationStatus.New, null) };

        Assert.That(ApplicationWizardDraft.Pick(applications, older)!.ApplicationId, Is.EqualTo(older));
    }

    [Test]
    public void Pick_ADraftAskedForThatIsNotOpen_FallsBackToTheNewest()
    {
        var newest = Guid.NewGuid();
        var sent = Guid.NewGuid();
        var applications = new[] { Item(newest, ApplicationStatus.New, null), Item(sent, ApplicationStatus.New, new DateTime(2026, 5, 2, 8, 0, 0, DateTimeKind.Utc)) };

        Assert.That(ApplicationWizardDraft.Pick(applications, sent)!.ApplicationId, Is.EqualTo(newest));
        Assert.That(ApplicationWizardDraft.Pick(applications, Guid.NewGuid())!.ApplicationId, Is.EqualTo(newest));
    }

    [Test]
    public void Pick_NoOpenDraft_IsNull()
    {
        var applications = new[] { Item(Guid.NewGuid(), ApplicationStatus.Approved, new DateTime(2026, 5, 2, 8, 0, 0, DateTimeKind.Utc)), Item(Guid.NewGuid(), ApplicationStatus.Cancelled, null) };

        Assert.That(ApplicationWizardDraft.Pick(applications, null), Is.Null);
        Assert.That(ApplicationWizardDraft.Pick([], null), Is.Null);
    }

    [Test]
    public void Restore_OtherInsuranceSurvivesSavingAndResuming()
    {
        var sent = CreateReviewReadyState(s => s with { HealthInsuranceCompanyId = null, HealthInsuranceCompanyOther = "Zahraniční pojišťovna" });

        var restored = ApplicationWizardDraft.Restore(new ApplicationWizardState(), SavedFrom(sent), CustomFields());

        Assert.That(restored.HealthInsuranceCompanyOther, Is.EqualTo("Zahraniční pojišťovna"));
        Assert.That(ApplicationWizardRequests.ChildInfo(restored, Defaults).HealthInsuranceCompanyOther, Is.EqualTo("Zahraniční pojišťovna"));
    }

    // ===== Restore: the inverse of ApplicationWizardRequests =====

    /// <summary>What the server holds after a submission of <paramref name="state"/> failed: the requests the wizard sent, read back.</summary>
    private static ApplicationWizardDraft.Saved SavedFrom(ApplicationWizardState state)
    {
        var child = ApplicationWizardRequests.ChildInfo(state, Defaults);
        var guardians = ApplicationWizardRequests.Guardians(state, Defaults);
        var consents = ApplicationWizardRequests.Consents(state, CreateCamp());
        var answers = ApplicationWizardRequests.CustomFieldValues(state, CustomFields());
        var fields = CustomFields().ToDictionary(f => f.Id);

        return new ApplicationWizardDraft.Saved(
            DraftId,
            new GetChildInfoResponse
            {
                FirstName = child.FirstName,
                LastName = child.LastName,
                DateOfBirth = child.DateOfBirth is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null,
                Gender = child.Gender,
                Nationality = child.Nationality,
                BirthNumber = child.BirthNumber,
                HealthInsuranceCompany = child.HealthInsuranceCompanyId is { } insurer ? new HealthInsuranceCompanyInfo { Id = insurer, Code = "111", Name = "VZP" } : null,
                HealthInsuranceCompanyOther = child.HealthInsuranceCompanyOther,
                HealthRestrictions = child.HealthRestrictions,
            },
            new GetGuardiansResponse
            {
                PrimaryGuardian = new PrimaryGuardianResponse
                {
                    FirstName = guardians.PrimaryGuardian!.FirstName,
                    LastName = guardians.PrimaryGuardian!.LastName,
                    Relationship = guardians.PrimaryGuardian!.Relationship,
                    Email = guardians.PrimaryGuardian!.Email,
                    Phone = guardians.PrimaryGuardian!.Phone,
                    Address = guardians.PrimaryGuardian!.Address,
                },
                SecondaryGuardian = guardians.SecondaryGuardian is { } secondary
                    ? new SecondaryGuardianResponse
                    {
                        FirstName = secondary.FirstName,
                        LastName = secondary.LastName,
                        Relationship = secondary.Relationship,
                        Email = secondary.Email,
                        Phone = secondary.Phone,
                        Address = secondary.Address,
                    }
                    : null,
            },
            new GetConsentsResponse
            {
                ApplicationId = DraftId,
                DataProcessingConsent = consents.DataProcessingConsent,
                CampTermsConsent = consents.CampTermsConsent,
                OrganizerPrivacyPolicyConsent = consents.OrganizerPrivacyPolicyConsent,
                OrganizerPrivacyPolicyVersion = consents.OrganizerPrivacyPolicyVersion,
                ParentNote = consents.ParentNote,
            },
            answers.Values.Select(v => Answer(fields[v.CustomFieldId], v.Value))
                .Append(new ApplicationCustomFieldValueItem { CustomFieldId = FileFieldId, FieldType = CustomFieldType.File, FileName = "bezinfekcnost.pdf" })
                .ToList(),
            [
                new ApplicationDocumentListItemResponse
                {
                    Id = Guid.Parse("12121212-1212-1212-1212-121212121212"),
                    RequiredDocumentId = ConsentDocumentId,
                    FileName = "souhlas.pdf",
                    Status = ApplicationDocumentStatus.PendingReview,
                    UploadedAt = new DateTime(2026, 2, 13, 12, 0, 0, DateTimeKind.Utc),
                },
            ]);
    }

    private static ApplicationCustomFieldValueItem Answer(CustomFieldResponse field, object? value) => field.FieldType switch
    {
        CustomFieldType.Number => new() { CustomFieldId = field.Id, FieldType = field.FieldType, NumberValue = (decimal?)value },
        CustomFieldType.Date => new() { CustomFieldId = field.Id, FieldType = field.FieldType, DateValue = DateTime.SpecifyKind((DateTime)value!, DateTimeKind.Utc) },
        CustomFieldType.Checkbox => new() { CustomFieldId = field.Id, FieldType = field.FieldType, BoolValue = (bool?)value },
        CustomFieldType.MultiSelect => new() { CustomFieldId = field.Id, FieldType = field.FieldType, MultiSelectValues = (string[]?)value },
        _ => new() { CustomFieldId = field.Id, FieldType = field.FieldType, StringValue = (string?)value },
    };

    [Test]
    public void Restore_GivesBackWhatTheWizardSent_AtTheFirstStep()
    {
        var sent = CreateReviewReadyState() with { SecondaryGuardianAddress = "Lipová 2, Tábor" };
        var loaded = new ApplicationWizardState
        {
            PrimaryGuardianEmail = sent.PrimaryGuardianEmail,
            OrganizerPrivacyPolicyContent = "Zásady pořadatele",
            OrganizerPrivacyPolicyVersion = 3,
            DataProcessingText = "Text pořadatele, jak je teď",
            DataProcessingVersion = 5,
            PrivacyPolicyConsentText = "Potvrzení, jak je teď",
            PrivacyPolicyConsentTextVersion = 6,
        };

        var restored = ApplicationWizardDraft.Restore(loaded, SavedFrom(sent), CustomFields());

        var expected = sent with
        {
            CurrentStep = 0,
            DraftApplicationId = DraftId,
            SavedNationality = sent.Nationality,
            HasSavedChild = true,
            // Consents are given at the submission, to the texts valid then (D-024): ticked again by the parent.
            DataProcessingConsent = false,
            CampTermsConsent = false,
            OrganizerPrivacyPolicyConsent = false,
            OrganizerPrivacyPolicyContent = "Zásady pořadatele",
            OrganizerPrivacyPolicyVersion = 3,
            // The organizer's consent texts are the ones loaded now, not the ones of the draft.
            DataProcessingText = "Text pořadatele, jak je teď",
            DataProcessingVersion = 5,
            PrivacyPolicyConsentText = "Potvrzení, jak je teď",
            PrivacyPolicyConsentTextVersion = 6,
        };
        // The dictionaries (and a MultiSelect's array) compare by content, the rest of the record field by field.
        var documents = new Dictionary<Guid, ApplicationWizardUploadedDocument>();
        var answers = new Dictionary<Guid, ApplicationWizardCustomFieldValue>();
        var errors = new Dictionary<string, string>();
        Assert.Multiple(() =>
        {
            Assert.That(restored with { UploadedDocuments = documents, CustomFieldValues = answers, ValidationErrors = errors },
                Is.EqualTo(expected with { UploadedDocuments = documents, CustomFieldValues = answers, ValidationErrors = errors }));
            Assert.That(restored.UploadedDocuments, Is.EqualTo(expected.UploadedDocuments));
            Assert.That(restored.CustomFieldValues.Keys, Is.EquivalentTo(expected.CustomFieldValues.Keys));
            foreach (var (fieldId, value) in expected.CustomFieldValues)
            {
                var back = restored.CustomFieldValues[fieldId];
                Assert.That(back with { MultiSelectValues = null }, Is.EqualTo(value with { MultiSelectValues = null }), $"field {value.FieldType}");
                Assert.That(back.MultiSelectValues, Is.EqualTo(value.MultiSelectValues), $"field {value.FieldType}");
            }
            Assert.That(restored.ValidationErrors, Is.Empty);
        });
    }

    [Test]
    public void Restore_KeepsTheAccountEmail_OverTheSavedOne()
    {
        var saved = SavedFrom(CreateReviewReadyState());
        saved.Guardians.PrimaryGuardian!.Email = "stary@example.cz";

        var restored = ApplicationWizardDraft.Restore(new ApplicationWizardState { PrimaryGuardianEmail = "ucet@example.cz" }, saved, CustomFields());

        Assert.That(restored.PrimaryGuardianEmail, Is.EqualTo("ucet@example.cz"));
    }

    // e2e flows/parent-drafts: the server keeps an empty secondary guardian row once the guardians step was saved without
    // one and returns it with all fields null; the restored step must not switch the second guardian on.
    [Test]
    public void Restore_AnEmptySavedSecondaryGuardian_LeavesTheSecondGuardianOff()
    {
        var saved = SavedFrom(CreateReviewReadyState() with { HasSecondaryGuardian = false });
        saved.Guardians.SecondaryGuardian = new SecondaryGuardianResponse { Id = Guid.NewGuid(), ApplicationId = DraftId };

        var restored = ApplicationWizardDraft.Restore(new ApplicationWizardState(), saved, CustomFields());

        Assert.Multiple(() =>
        {
            Assert.That(restored.HasSecondaryGuardian, Is.False);
            Assert.That(restored.SecondaryGuardianFirstName, Is.Null);
            Assert.That(restored.SecondaryGuardianEmail, Is.Null);
        });
    }

    // A draft that only got a document in the wizard: the steps were never saved, the server answers empty.
    [Test]
    public void Restore_ADraftWithOnlyADocument_LeavesTheStepsEmpty()
    {
        var saved = new ApplicationWizardDraft.Saved(DraftId, new GetChildInfoResponse(), new GetGuardiansResponse(),
            new GetConsentsResponse { ApplicationId = DraftId }, [],
            [new ApplicationDocumentListItemResponse { Id = Guid.NewGuid(), RequiredDocumentId = InsuranceCardDocumentId, FileName = "karta.png", Status = ApplicationDocumentStatus.PendingReview }]);
        var loaded = new ApplicationWizardState { PrimaryGuardianEmail = "ucet@example.cz" };

        var restored = ApplicationWizardDraft.Restore(loaded, saved, CustomFields());

        Assert.Multiple(() =>
        {
            Assert.That(restored.DraftApplicationId, Is.EqualTo(DraftId));
            Assert.That(restored.FirstName, Is.Empty);
            Assert.That(restored.DateOfBirth, Is.Null);
            Assert.That(restored.Gender, Is.Null);
            Assert.That(restored.Nationality, Is.EqualTo("CZ"));
            Assert.That(restored.PrimaryGuardianEmail, Is.EqualTo("ucet@example.cz"));
            Assert.That(restored.PrimaryGuardianRelationship, Is.Null);
            Assert.That(restored.HasSecondaryGuardian, Is.False);
            Assert.That(restored.UploadedDocuments.Keys, Is.EqualTo(new[] { InsuranceCardDocumentId }));
            Assert.That(restored.CustomFieldValues, Is.Empty);
        });
    }

    // B-056: a submitted application keeps the document the organizer rejected next to the one uploaded again; restoring
    // it for completion threw on the duplicate requirement. The newest upload counts, a rejected one keeps its comment.
    [Test]
    public void Restore_ASubmittedApplication_TakesTheNewestDocumentOfEachRequirement()
    {
        var newer = Guid.NewGuid();
        var rejectedId = Guid.NewGuid();
        var saved = new ApplicationWizardDraft.Saved(DraftId, new GetChildInfoResponse(), new GetGuardiansResponse(),
            new GetConsentsResponse { ApplicationId = DraftId }, [],
            [
                new ApplicationDocumentListItemResponse
                {
                    Id = Guid.NewGuid(), RequiredDocumentId = ConsentDocumentId, FileName = "stary.pdf", Status = ApplicationDocumentStatus.Rejected,
                    ReviewComment = "Chybí podpis.", UploadedAt = new DateTime(2026, 2, 10, 8, 0, 0, DateTimeKind.Utc),
                },
                new ApplicationDocumentListItemResponse
                {
                    Id = newer, RequiredDocumentId = ConsentDocumentId, FileName = "novy.pdf", Status = ApplicationDocumentStatus.PendingReview,
                    UploadedAt = new DateTime(2026, 2, 11, 8, 0, 0, DateTimeKind.Utc),
                },
                new ApplicationDocumentListItemResponse
                {
                    Id = rejectedId, RequiredDocumentId = InsuranceCardDocumentId, FileName = "karta.png", Status = ApplicationDocumentStatus.Rejected,
                    ReviewComment = "Nečitelné.", UploadedAt = new DateTime(2026, 2, 10, 8, 0, 0, DateTimeKind.Utc),
                },
            ]);

        var restored = ApplicationWizardDraft.Restore(new ApplicationWizardState(), saved, CustomFields());

        Assert.Multiple(() =>
        {
            Assert.That(restored.UploadedDocuments[ConsentDocumentId].DocumentId, Is.EqualTo(newer));
            Assert.That(restored.UploadedDocuments[ConsentDocumentId].IsRejected, Is.False);
            Assert.That(restored.UploadedDocuments[InsuranceCardDocumentId].DocumentId, Is.EqualTo(rejectedId));
            Assert.That(restored.UploadedDocuments[InsuranceCardDocumentId].IsRejected, Is.True);
            Assert.That(restored.UploadedDocuments[InsuranceCardDocumentId].ReviewComment, Is.EqualTo("Nečitelné."));
        });
    }

    // B-056: what the wizard sends back for a completed application must not wipe what the organizer has. A File answer
    // is on the server already: the answers request leaves it out (the server keeps the file), the rest goes back as it was.
    [Test]
    public void Restore_ThenTheRequests_SendBackWhatTheServerHolds_WithoutTheStoredFile()
    {
        var sent = CreateReviewReadyState() with { SecondaryGuardianAddress = "Lipová 2, Tábor" };
        var loaded = new ApplicationWizardState { PrimaryGuardianEmail = sent.PrimaryGuardianEmail };

        var restored = ApplicationWizardDraft.Restore(loaded, SavedFrom(sent), CustomFields());

        var answers = ApplicationWizardRequests.CustomFieldValues(restored, CustomFields());
        Assert.Multiple(() =>
        {
            Assert.That(ApplicationWizardRequests.ChildInfo(restored, Defaults), Is.EqualTo(ApplicationWizardRequests.ChildInfo(sent, Defaults)).UsingPropertiesComparer());
            Assert.That(ApplicationWizardRequests.Guardians(restored, Defaults).PrimaryGuardian,
                Is.EqualTo(ApplicationWizardRequests.Guardians(sent, Defaults).PrimaryGuardian).UsingPropertiesComparer());
            Assert.That(ApplicationWizardRequests.Guardians(restored, Defaults).SecondaryGuardian,
                Is.EqualTo(ApplicationWizardRequests.Guardians(sent, Defaults).SecondaryGuardian).UsingPropertiesComparer());
            Assert.That(answers.Values.Select(v => v.CustomFieldId), Does.Not.Contain(FileFieldId));
            Assert.That(answers.Values.Select(v => v.CustomFieldId),
                Is.EquivalentTo(ApplicationWizardRequests.CustomFieldValues(sent, CustomFields()).Values.Select(v => v.CustomFieldId)));
            Assert.That(ApplicationWizardRequests.Consents(restored, CreateCamp()).ParentNote, Is.EqualTo(sent.ParentNote));
        });
    }

    [Test]
    public void Restore_DropsAnswersOfFieldsTheCampNoLongerHas()
    {
        var gone = Guid.NewGuid();
        var saved = new ApplicationWizardDraft.Saved(DraftId, new GetChildInfoResponse(), new GetGuardiansResponse(),
            new GetConsentsResponse(),
            [
                new ApplicationCustomFieldValueItem { CustomFieldId = gone, FieldType = CustomFieldType.ShortText, StringValue = "staré" },
                new ApplicationCustomFieldValueItem { CustomFieldId = ShortTextFieldId, FieldType = CustomFieldType.ShortText, StringValue = "Honza" },
            ],
            []);

        var restored = ApplicationWizardDraft.Restore(new ApplicationWizardState(), saved, CustomFields());

        Assert.That(restored.CustomFieldValues.Keys, Is.EqualTo(new[] { ShortTextFieldId }));
    }

    // ===== StartOver =====

    [Test]
    public void StartOver_EmptiesTheWizard_KeepingWhatWasLoadedForTheAccountAndTheCamp()
    {
        var filled = CreateReviewReadyState(s => s with
        {
            DraftApplicationId = DraftId,
            OrganizerPrivacyPolicyContent = "Zásady pořadatele",
            OrganizerPrivacyPolicyVersion = 3,
        });

        var fresh = ApplicationWizardDraft.StartOver(filled);

        Assert.That(fresh, Is.EqualTo(new ApplicationWizardState
        {
            PrimaryGuardianEmail = filled.PrimaryGuardianEmail,
            OrganizerPrivacyPolicyContent = "Zásady pořadatele",
            OrganizerPrivacyPolicyVersion = 3,
            DataProcessingText = filled.DataProcessingText,
            DataProcessingVersion = filled.DataProcessingVersion,
            PrivacyPolicyConsentText = filled.PrivacyPolicyConsentText,
            PrivacyPolicyConsentTextVersion = filled.PrivacyPolicyConsentTextVersion,
            UploadedDocuments = fresh.UploadedDocuments,
            CustomFieldValues = fresh.CustomFieldValues,
            ValidationErrors = fresh.ValidationErrors,
        }));
        Assert.That(fresh.DraftApplicationId, Is.Null);
        Assert.That(fresh.UploadedDocuments, Is.Empty);
        Assert.That(fresh.CustomFieldValues, Is.Empty);
    }
}
