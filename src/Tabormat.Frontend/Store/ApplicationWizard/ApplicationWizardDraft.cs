using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.ApplicationWizard;

/// <summary>
/// B-023: the wizard continues the parent's unsent draft of the camp instead of starting a new one. Which draft, how what
/// the server holds of it (the inverse of <see cref="ApplicationWizardRequests"/>) goes back into the store, and the
/// empty wizard after "Začít znovu". The completion mode (B-056) restores a submitted application waiting for completion
/// the same way.
/// </summary>
public static class ApplicationWizardDraft
{
    /// <summary>What the server holds of a draft (the steps are saved only by a submission, a failed one leaves them, the
    /// documents right when they are uploaded) or of a submitted application the parent completes.</summary>
    public sealed record Saved(
        Guid ApplicationId,
        GetChildInfoResponse Child,
        GetGuardiansResponse Guardians,
        GetConsentsResponse Consents,
        IReadOnlyList<ApplicationCustomFieldValueItem> Answers,
        IReadOnlyList<ApplicationDocumentListItemResponse> Documents,
        ChildProfileSelection? Profile = null,
        long? DraftVersion = null);

    /// <summary>An application the parent has not sent yet and can continue (a cancelled draft is closed).</summary>
    public static bool IsOpenDraft(ParentApplicationListItemResponse application)
        => application.SubmittedAt is null
           && application.Status == ApplicationStatus.New;

    /// <summary>
    /// The draft to continue among the parent's applications of the camp, newest first: the one asked for (the "draft"
    /// link of the application detail) when it is an open draft, otherwise the newest open draft; null when there is none.
    /// </summary>
    public static ParentApplicationListItemResponse? Pick(IEnumerable<ParentApplicationListItemResponse> applications, Guid? preferredId)
    {
        var drafts = applications.Where(IsOpenDraft).ToList();
        return drafts.FirstOrDefault(a => a.ApplicationId == preferredId) ?? drafts.FirstOrDefault();
    }

    /// <summary>
    /// The wizard state with what the server holds of <paramref name="draft"/>, at the first step. What the wizard loaded
    /// for the account and the camp stays from <paramref name="current"/>: the primary guardian's e-mail (the account's)
    /// and the organizer's privacy policy and consent texts. The consents are not ticked again: they are given at the submission, to the
    /// texts valid then (D-024), only the parent's note comes back. Answers of fields the camp no longer has are dropped.
    /// </summary>
    public static ApplicationWizardState Restore(
        ApplicationWizardState current, Saved draft, IEnumerable<CustomFieldResponse> customFields)
    {
        var child = draft.Child;
        var primary = draft.Guardians.PrimaryGuardian;
        // The server keeps an empty secondary guardian row (all fields null) once the guardians step was saved without one,
        // and returns it: only a guardian with some data counts, otherwise the restored step would demand an empty one.
        var secondary = draft.Guardians.SecondaryGuardian is { } saved
            && new[] { saved.FirstName, saved.LastName, saved.Email, saved.Phone, saved.Address }.Any(v => !string.IsNullOrWhiteSpace(v))
                ? saved
                : null;
        var fieldTypes = customFields.ToDictionary(f => f.Id, f => f.FieldType);

        return new ApplicationWizardState
        {
            CurrentStep = 0,
            DraftApplicationId = draft.ApplicationId,
            DraftVersion = draft.DraftVersion,
            Profile = draft.Profile,
            HasSavedChild = !string.IsNullOrWhiteSpace(child.FirstName) || !string.IsNullOrWhiteSpace(child.LastName),

            FirstName = child.FirstName ?? string.Empty,
            LastName = child.LastName ?? string.Empty,
            DateOfBirth = child.DateOfBirth is { } dateOfBirth ? DateOnly.FromDateTime(dateOfBirth) : null,
            Gender = child.Gender,
            Nationality = string.IsNullOrWhiteSpace(child.Nationality) ? current.Nationality : child.Nationality,
            SavedNationality = child.Nationality,
            BirthNumber = child.BirthNumber,
            HealthInsuranceCompanyId = child.HealthInsuranceCompany?.Id,
            HealthInsuranceCompanyOther = child.HealthInsuranceCompanyOther,
            HealthRestrictions = child.HealthRestrictions,

            PrimaryGuardianFirstName = primary?.FirstName ?? string.Empty,
            PrimaryGuardianLastName = primary?.LastName ?? string.Empty,
            PrimaryGuardianRelationship = primary?.Relationship,
            PrimaryGuardianEmail = string.IsNullOrWhiteSpace(current.PrimaryGuardianEmail)
                ? primary?.Email ?? string.Empty
                : current.PrimaryGuardianEmail,
            PrimaryGuardianPhone = primary?.Phone ?? string.Empty,
            PrimaryGuardianAddress = primary?.Address,

            HasSecondaryGuardian = secondary is not null,
            SecondaryGuardianFirstName = secondary?.FirstName,
            SecondaryGuardianLastName = secondary?.LastName,
            SecondaryGuardianRelationship = secondary?.Relationship,
            SecondaryGuardianEmail = secondary?.Email,
            SecondaryGuardianPhone = secondary?.Phone,
            SecondaryGuardianAddress = secondary?.Address,

            ParentNote = draft.Consents.ParentNote,
            OrganizerPrivacyPolicyContent = current.OrganizerPrivacyPolicyContent,
            OrganizerPrivacyPolicyVersion = current.OrganizerPrivacyPolicyVersion,
            DataProcessingText = current.DataProcessingText,
            DataProcessingVersion = current.DataProcessingVersion,
            PrivacyPolicyConsentText = current.PrivacyPolicyConsentText,
            PrivacyPolicyConsentTextVersion = current.PrivacyPolicyConsentTextVersion,

            // A submitted application keeps a rejected document next to the one uploaded again: the latest one counts.
            UploadedDocuments = draft.Documents
                .GroupBy(d => d.RequiredDocumentId)
                .Select(documents => documents.OrderByDescending(d => d.UploadedAt).First())
                .ToDictionary(
                    d => d.RequiredDocumentId,
                    d => new ApplicationWizardUploadedDocument(d.RequiredDocumentId, d.Id, d.FileName, d.Status, d.UploadedAt, d.ReviewComment, d.IssuedOn, d.Validity)),
            CustomFieldValues = draft.Answers
                .Where(answer => fieldTypes.ContainsKey(answer.CustomFieldId))
                .ToDictionary(answer => answer.CustomFieldId, answer => Answer(answer, fieldTypes[answer.CustomFieldId])),
        };
    }

    /// <summary>"Začít znovu": an empty wizard that keeps what was loaded for the account and the camp.</summary>
    public static ApplicationWizardState StartOver(ApplicationWizardState current) => new()
    {
        PrimaryGuardianEmail = current.PrimaryGuardianEmail,
        OrganizerPrivacyPolicyContent = current.OrganizerPrivacyPolicyContent,
        OrganizerPrivacyPolicyVersion = current.OrganizerPrivacyPolicyVersion,
        DataProcessingText = current.DataProcessingText,
        DataProcessingVersion = current.DataProcessingVersion,
        PrivacyPolicyConsentText = current.PrivacyPolicyConsentText,
        PrivacyPolicyConsentTextVersion = current.PrivacyPolicyConsentTextVersion,
    };

    // A File answer is on the server already: the wizard shows its name and does not upload it again.
    internal static ApplicationWizardCustomFieldValue Answer(ApplicationCustomFieldValueItem answer, CustomFieldType fieldType)
        => new(
            CustomFieldId: answer.CustomFieldId,
            FieldType: fieldType,
            StringValue: fieldType == CustomFieldType.File ? answer.FileName : answer.StringValue,
            NumberValue: answer.NumberValue,
            DateValue: answer.DateValue is { } date ? DateOnly.FromDateTime(date) : null,
            BoolValue: answer.BoolValue,
            MultiSelectValues: answer.MultiSelectValues,
            FileName: answer.FileName);
}
