using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.ApplicationWizard;

// Wizard navigation
public record SetApplicationWizardStepAction(int Step);
public record NextApplicationWizardStepAction;
public record PreviousApplicationWizardStepAction;

// Step 1: Child info
public record ConfirmChildProfileAction(bool Confirmed);
public record SetChildFirstNameAction(string FirstName);
public record SetChildLastNameAction(string LastName);
public record SetChildDateOfBirthAction(DateOnly? DateOfBirth);
public record SetChildGenderAction(Gender? Gender);
public record SetChildNationalityAction(string Nationality);
public record SetChildSavedNationalityAction(string? Nationality);
public record SetChildBirthNumberAction(string? BirthNumber);
public record SetChildHealthInsuranceCompanyAction(Guid? HealthInsuranceCompanyId);
public record SetChildHealthInsuranceCompanyOtherAction(string? HealthInsuranceCompanyOther);
public record SetChildHealthRestrictionsAction(string? HealthRestrictions);

// Step 2: Guardians
public record SetPrimaryGuardianFirstNameAction(string FirstName);
public record SetPrimaryGuardianLastNameAction(string LastName);
public record SetPrimaryGuardianRelationshipAction(Relationship? Relationship);
public record PrefillPrimaryGuardianAction(ParentProfileRequest Profile, ApplicationFieldModes Fields);
public record SetPrimaryGuardianEmailAction(string Email);
public record SetPrimaryGuardianPhoneAction(string Phone);
public record SetPrimaryGuardianAddressAction(string? Address);
public record SetHasSecondaryGuardianAction(bool HasSecondaryGuardian);
public record SetSecondaryGuardianFirstNameAction(string? FirstName);
public record SetSecondaryGuardianLastNameAction(string? LastName);
public record SetSecondaryGuardianRelationshipAction(Relationship? Relationship);
public record SetSecondaryGuardianEmailAction(string? Email);
public record SetSecondaryGuardianPhoneAction(string? Phone);
public record SetSecondaryGuardianAddressAction(string? Address);

// Step 3: Consents
public record SetDataProcessingConsentAction(bool Value);
public record SetCampTermsConsentAction(bool Value);
public record SetOrganizerPrivacyPolicyConsentAction(bool Value);
public record SetOrganizerPrivacyPolicyContentAction(string? Content, int Version);
public record SetOrganizerConsentTextsAction(string? DataProcessingText, int DataProcessingVersion, string? PrivacyPolicyConsentText, int PrivacyPolicyConsentTextVersion);
public record SetParentNoteAction(string? Value);

// Step 4: Documents
public record SetApplicationWizardDraftApplicationIdAction(Guid? ApplicationId);
public record SetApplicationWizardUploadedDocumentAction(ApplicationWizardUploadedDocument Document);
/// <summary>The document of a requirement was removed from the draft (B-066): the requirement is missing again.</summary>
public record RemoveApplicationWizardUploadedDocumentAction(Guid RequiredDocumentId);

// Step 5: Custom fields
public record SetApplicationWizardCustomFieldValueAction(ApplicationWizardCustomFieldValue Value);
public record RemoveApplicationWizardCustomFieldValueAction(Guid CustomFieldId);

// Validation
public record SetApplicationWizardValidationErrorsAction(Dictionary<string, string> Errors);
public record ClearApplicationWizardValidationErrorsAction;

// Reset
public record ResetApplicationWizardAction;

// B-023: the parent's unsent draft
/// <summary>The wizard continues a draft: the state built by <see cref="ApplicationWizardDraft.Restore"/>.</summary>
public record RestoreApplicationWizardDraftAction(ApplicationWizardState Restored);
/// <summary>"Začít znovu" after the draft was deleted: empty, but keeps what was loaded for the account and the camp.</summary>
public record StartApplicationWizardOverAction;
