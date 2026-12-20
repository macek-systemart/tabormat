using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;

namespace Tabormat.Frontend.Store.ApplicationWizard;

public record ApplicationWizardUploadedDocument(
    Guid RequiredDocumentId,
    Guid DocumentId,
    string FileName,
    ApplicationDocumentStatus Status,
    DateTime UploadedAt,
    string? ReviewComment = null,
    DateTime? IssuedOn = null,
    DocumentValidityState Validity = DocumentValidityState.NotApplicable)
{
    /// <summary>
    /// The organizer rejected it (only in a submitted application the parent completes, B-056): it counts as missing,
    /// as on the server, and the parent uploads it again.
    /// </summary>
    public bool IsRejected => Status == ApplicationDocumentStatus.Rejected;

    /// <summary>The validity of the document ends before the end of the event (D-138): the parent is told and may upload a newer one.</summary>
    public bool IsExpired => Validity == DocumentValidityState.Expired;
}

public record ApplicationWizardCustomFieldValue(
    Guid CustomFieldId,
    CustomFieldType FieldType,
    string? StringValue = null,
    decimal? NumberValue = null,
    DateOnly? DateValue = null,
    bool? BoolValue = null,
    string[]? MultiSelectValues = null,
    string? FileName = null);

[FeatureState]
public record ApplicationWizardState
{
    public int CurrentStep { get; init; }

    public long? DraftVersion { get; init; }
    public ChildProfileSelection? Profile { get; init; }
    public bool ProfileConfirmed { get; init; }
    public bool NeedsProfileConfirmation => Profile is not null && !ProfileConfirmed;
    public bool HasSavedChild { get; init; }
    public bool HasFiles => UploadedDocuments.Count > 0 || CustomFieldValues.Values.Any(a => a.FileName is not null);
    public IReadOnlyCollection<string> ImportedFields { get; init; } = [];
    public IReadOnlyCollection<Guid> ImportedAnswers { get; init; } = [];

    // Step 1: Child info
    public string FirstName { get; init; } = string.Empty;
    public string LastName { get; init; } = string.Empty;
    public DateOnly? DateOfBirth { get; init; }
    public Gender? Gender { get; init; }
    public string Nationality { get; init; } = "CZ";
    /// <summary>The nationality the server holds of the child; null before the first save. It counts where the camp stopped asking for it.</summary>
    public string? SavedNationality { get; init; }
    public string? BirthNumber { get; init; }
    public Guid? HealthInsuranceCompanyId { get; init; }
    public string? HealthInsuranceCompanyOther { get; init; }
    public string? HealthRestrictions { get; init; }

    // Step 2: Guardians
    public string PrimaryGuardianFirstName { get; init; } = string.Empty;
    public string PrimaryGuardianLastName { get; init; } = string.Empty;
    public Relationship? PrimaryGuardianRelationship { get; init; }
    public string PrimaryGuardianEmail { get; init; } = string.Empty;
    public string PrimaryGuardianPhone { get; init; } = string.Empty;
    public string? PrimaryGuardianAddress { get; init; }

    public bool HasSecondaryGuardian { get; init; }
    public string? SecondaryGuardianFirstName { get; init; }
    public string? SecondaryGuardianLastName { get; init; }
    public Relationship? SecondaryGuardianRelationship { get; init; }
    public string? SecondaryGuardianEmail { get; init; }
    public string? SecondaryGuardianPhone { get; init; }
    public string? SecondaryGuardianAddress { get; init; }

    // Step 3: Consents
    public bool DataProcessingConsent { get; init; }
    public bool CampTermsConsent { get; init; }
    public bool OrganizerPrivacyPolicyConsent { get; init; }
    public string? OrganizerPrivacyPolicyContent { get; init; }
    public int OrganizerPrivacyPolicyVersion { get; init; }
    /// <summary>The organizer's own text of the consent to the processing (the label of the box) and its version; null while it has written none.</summary>
    public string? DataProcessingText { get; init; }
    public int DataProcessingVersion { get; init; }
    /// <summary>The organizer's own text of the confirmation of its privacy policy and its version; null while it has written none.</summary>
    public string? PrivacyPolicyConsentText { get; init; }
    public int PrivacyPolicyConsentTextVersion { get; init; }
    public string? ParentNote { get; init; }

    // Step 4: Documents
    public Guid? DraftApplicationId { get; init; }
    public Dictionary<Guid, ApplicationWizardUploadedDocument> UploadedDocuments { get; init; } = new();

    // Step 5: Custom fields
    public Dictionary<Guid, ApplicationWizardCustomFieldValue> CustomFieldValues { get; init; } = new();

    /// <summary>The questions whose answer the parent took back: the server may hold one from the draft, so the submit has to say it is gone.</summary>
    public IReadOnlyCollection<Guid> ClearedCustomFieldIds { get; init; } = [];

    public Dictionary<string, string> ValidationErrors { get; init; } = new();
}
