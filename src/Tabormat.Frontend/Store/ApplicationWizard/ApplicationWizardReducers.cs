using Fluxor;
using Tabormat.Shared;

namespace Tabormat.Frontend.Store.ApplicationWizard;

public static class ApplicationWizardReducers
{
    private const int LastStepIndex = 6;

    [ReducerMethod]
    public static ApplicationWizardState ConfirmProfile(ApplicationWizardState state, ConfirmChildProfileAction action)
        => state with { ProfileConfirmed = state.Profile is not null && action.Confirmed };

    [ReducerMethod]
    public static ApplicationWizardState ChooseProfile(ApplicationWizardState state, ChooseChildProfileAction action)
        => ApplicationWizardProfile.Apply(state, action);

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetApplicationWizardStepAction(
        ApplicationWizardState state,
        SetApplicationWizardStepAction action)
        => state with
        {
            ProfileConfirmed = false,
            CurrentStep = Math.Clamp(action.Step, 0, LastStepIndex),
            ValidationErrors = new()
        };

    [ReducerMethod(typeof(NextApplicationWizardStepAction))]
    public static ApplicationWizardState ReduceNextApplicationWizardStepAction(ApplicationWizardState state)
        => state with
        {
            ProfileConfirmed = false,
            CurrentStep = Math.Min(state.CurrentStep + 1, LastStepIndex),
            ValidationErrors = new()
        };

    [ReducerMethod(typeof(PreviousApplicationWizardStepAction))]
    public static ApplicationWizardState ReducePreviousApplicationWizardStepAction(ApplicationWizardState state)
        => state with
        {
            ProfileConfirmed = false,
            CurrentStep = Math.Max(state.CurrentStep - 1, 0),
            ValidationErrors = new()
        };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildFirstNameAction(
        ApplicationWizardState state,
        SetChildFirstNameAction action)
        => state with { ProfileConfirmed = false, FirstName = action.FirstName };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildLastNameAction(
        ApplicationWizardState state,
        SetChildLastNameAction action)
        => state with { ProfileConfirmed = false, LastName = action.LastName };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildDateOfBirthAction(
        ApplicationWizardState state,
        SetChildDateOfBirthAction action)
        => state with { ProfileConfirmed = false, DateOfBirth = action.DateOfBirth };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildGenderAction(
        ApplicationWizardState state,
        SetChildGenderAction action)
        => state with { ProfileConfirmed = false, Gender = action.Gender };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildNationalityAction(
        ApplicationWizardState state,
        SetChildNationalityAction action)
        => state with { ProfileConfirmed = false, Nationality = action.Nationality };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildSavedNationalityAction(
        ApplicationWizardState state,
        SetChildSavedNationalityAction action)
        => state with { SavedNationality = action.Nationality };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildBirthNumberAction(
        ApplicationWizardState state,
        SetChildBirthNumberAction action)
        => state with { ProfileConfirmed = false, BirthNumber = action.BirthNumber };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildHealthInsuranceCompanyAction(
        ApplicationWizardState state,
        SetChildHealthInsuranceCompanyAction action)
        => state with { ProfileConfirmed = false, HealthInsuranceCompanyId = action.HealthInsuranceCompanyId, HealthInsuranceCompanyOther = null };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildHealthInsuranceCompanyOtherAction(
        ApplicationWizardState state,
        SetChildHealthInsuranceCompanyOtherAction action)
        => state with { ProfileConfirmed = false, HealthInsuranceCompanyId = null, HealthInsuranceCompanyOther = action.HealthInsuranceCompanyOther };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetChildHealthRestrictionsAction(
        ApplicationWizardState state,
        SetChildHealthRestrictionsAction action)
        => state with { ProfileConfirmed = false, HealthRestrictions = action.HealthRestrictions };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetPrimaryGuardianFirstNameAction(
        ApplicationWizardState state,
        SetPrimaryGuardianFirstNameAction action)
        => state with { PrimaryGuardianFirstName = action.FirstName };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetPrimaryGuardianLastNameAction(
        ApplicationWizardState state,
        SetPrimaryGuardianLastNameAction action)
        => state with { PrimaryGuardianLastName = action.LastName };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetPrimaryGuardianRelationshipAction(
        ApplicationWizardState state,
        SetPrimaryGuardianRelationshipAction action)
        => state with { PrimaryGuardianRelationship = action.Relationship };

    [ReducerMethod]
    public static ApplicationWizardState ReducePrefillPrimaryGuardianAction(ApplicationWizardState state, PrefillPrimaryGuardianAction action)
    {
        var (profile, fields) = action;
        if (!profile.PrefillGuardian || !fields.HasPrimaryGuardian || state.DraftApplicationId is not null)
            return state;

        bool CanFill(string key, string? current) => !fields.IsHidden(key) && string.IsNullOrWhiteSpace(current);
        return state with
        {
            PrimaryGuardianFirstName = CanFill(ApplicationFieldCatalog.PrimaryGuardianName, state.PrimaryGuardianFirstName)
                ? profile.FirstName ?? string.Empty : state.PrimaryGuardianFirstName,
            PrimaryGuardianLastName = CanFill(ApplicationFieldCatalog.PrimaryGuardianName, state.PrimaryGuardianLastName)
                ? profile.LastName ?? string.Empty : state.PrimaryGuardianLastName,
            PrimaryGuardianRelationship = fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianRelationship)
                ? state.PrimaryGuardianRelationship : state.PrimaryGuardianRelationship ?? profile.Relationship,
            PrimaryGuardianPhone = CanFill(ApplicationFieldCatalog.PrimaryGuardianPhone, state.PrimaryGuardianPhone)
                ? profile.Phone ?? string.Empty : state.PrimaryGuardianPhone,
            PrimaryGuardianAddress = CanFill(ApplicationFieldCatalog.PrimaryGuardianAddress, state.PrimaryGuardianAddress)
                ? profile.Address : state.PrimaryGuardianAddress,
        };
    }

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetPrimaryGuardianEmailAction(
        ApplicationWizardState state,
        SetPrimaryGuardianEmailAction action)
        => state with { PrimaryGuardianEmail = action.Email };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetPrimaryGuardianPhoneAction(
        ApplicationWizardState state,
        SetPrimaryGuardianPhoneAction action)
        => state with { PrimaryGuardianPhone = action.Phone };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetPrimaryGuardianAddressAction(
        ApplicationWizardState state,
        SetPrimaryGuardianAddressAction action)
        => state with { PrimaryGuardianAddress = action.Address };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetHasSecondaryGuardianAction(
        ApplicationWizardState state,
        SetHasSecondaryGuardianAction action)
    {
        if (action.HasSecondaryGuardian)
        {
            return state with { HasSecondaryGuardian = true };
        }

        return state with
        {
            HasSecondaryGuardian = false,
            SecondaryGuardianFirstName = null,
            SecondaryGuardianLastName = null,
            SecondaryGuardianRelationship = null,
            SecondaryGuardianEmail = null,
            SecondaryGuardianPhone = null,
            SecondaryGuardianAddress = null
        };
    }

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetSecondaryGuardianFirstNameAction(
        ApplicationWizardState state,
        SetSecondaryGuardianFirstNameAction action)
        => state with { SecondaryGuardianFirstName = action.FirstName };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetSecondaryGuardianLastNameAction(
        ApplicationWizardState state,
        SetSecondaryGuardianLastNameAction action)
        => state with { SecondaryGuardianLastName = action.LastName };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetSecondaryGuardianRelationshipAction(
        ApplicationWizardState state,
        SetSecondaryGuardianRelationshipAction action)
        => state with { SecondaryGuardianRelationship = action.Relationship };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetSecondaryGuardianEmailAction(
        ApplicationWizardState state,
        SetSecondaryGuardianEmailAction action)
        => state with { SecondaryGuardianEmail = action.Email };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetSecondaryGuardianPhoneAction(
        ApplicationWizardState state,
        SetSecondaryGuardianPhoneAction action)
        => state with { SecondaryGuardianPhone = action.Phone };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetSecondaryGuardianAddressAction(
        ApplicationWizardState state,
        SetSecondaryGuardianAddressAction action)
        => state with { SecondaryGuardianAddress = action.Address };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetDataProcessingConsentAction(
        ApplicationWizardState state,
        SetDataProcessingConsentAction action)
        => state with { DataProcessingConsent = action.Value };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetCampTermsConsentAction(
        ApplicationWizardState state,
        SetCampTermsConsentAction action)
        => state with { CampTermsConsent = action.Value };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetOrganizerPrivacyPolicyConsentAction(
        ApplicationWizardState state,
        SetOrganizerPrivacyPolicyConsentAction action)
        => state with { OrganizerPrivacyPolicyConsent = action.Value };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetOrganizerPrivacyPolicyContentAction(
        ApplicationWizardState state,
        SetOrganizerPrivacyPolicyContentAction action)
        => state with { OrganizerPrivacyPolicyContent = action.Content, OrganizerPrivacyPolicyVersion = action.Version };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetOrganizerConsentTextsAction(
        ApplicationWizardState state,
        SetOrganizerConsentTextsAction action)
        => state with
        {
            DataProcessingText = action.DataProcessingText,
            DataProcessingVersion = action.DataProcessingVersion,
            PrivacyPolicyConsentText = action.PrivacyPolicyConsentText,
            PrivacyPolicyConsentTextVersion = action.PrivacyPolicyConsentTextVersion,
        };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetParentNoteAction(
        ApplicationWizardState state,
        SetParentNoteAction action)
        => state with { ParentNote = action.Value };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetApplicationWizardDraftApplicationIdAction(
        ApplicationWizardState state,
        SetApplicationWizardDraftApplicationIdAction action)
        => state with { DraftApplicationId = action.ApplicationId };

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetApplicationWizardUploadedDocumentAction(
        ApplicationWizardState state,
        SetApplicationWizardUploadedDocumentAction action)
    {
        var documents = new Dictionary<Guid, ApplicationWizardUploadedDocument>(state.UploadedDocuments)
        {
            [action.Document.RequiredDocumentId] = action.Document
        };

        return state with { UploadedDocuments = documents };
    }

    [ReducerMethod]
    public static ApplicationWizardState ReduceRemoveApplicationWizardUploadedDocumentAction(
        ApplicationWizardState state,
        RemoveApplicationWizardUploadedDocumentAction action)
    {
        if (!state.UploadedDocuments.ContainsKey(action.RequiredDocumentId))
        {
            return state;
        }

        var documents = new Dictionary<Guid, ApplicationWizardUploadedDocument>(state.UploadedDocuments);
        documents.Remove(action.RequiredDocumentId);
        return state with { UploadedDocuments = documents };
    }

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetApplicationWizardCustomFieldValueAction(
        ApplicationWizardState state,
        SetApplicationWizardCustomFieldValueAction action)
    {
        var values = new Dictionary<Guid, ApplicationWizardCustomFieldValue>(state.CustomFieldValues)
        {
            [action.Value.CustomFieldId] = action.Value
        };

        return state with { ProfileConfirmed = false, CustomFieldValues = values };
    }

    [ReducerMethod]
    public static ApplicationWizardState ReduceRemoveApplicationWizardCustomFieldValueAction(
        ApplicationWizardState state,
        RemoveApplicationWizardCustomFieldValueAction action)
    {
        if (!state.CustomFieldValues.ContainsKey(action.CustomFieldId))
        {
            return state;
        }

        var values = new Dictionary<Guid, ApplicationWizardCustomFieldValue>(state.CustomFieldValues);
        values.Remove(action.CustomFieldId);
        return state with { ProfileConfirmed = false, CustomFieldValues = values, ClearedCustomFieldIds = [.. state.ClearedCustomFieldIds.Append(action.CustomFieldId).Distinct()] };
    }

    [ReducerMethod]
    public static ApplicationWizardState ReduceSetApplicationWizardValidationErrorsAction(
        ApplicationWizardState state,
        SetApplicationWizardValidationErrorsAction action)
        => state with { ValidationErrors = action.Errors };

    [ReducerMethod(typeof(ClearApplicationWizardValidationErrorsAction))]
    public static ApplicationWizardState ReduceClearApplicationWizardValidationErrorsAction(
        ApplicationWizardState state)
        => state with { ValidationErrors = new() };

    [ReducerMethod(typeof(ResetApplicationWizardAction))]
    public static ApplicationWizardState ReduceResetApplicationWizardAction(ApplicationWizardState state)
        => new();

    [ReducerMethod]
    public static ApplicationWizardState ReduceRestoreApplicationWizardDraftAction(
        ApplicationWizardState state,
        RestoreApplicationWizardDraftAction action)
        => action.Restored;

    [ReducerMethod(typeof(StartApplicationWizardOverAction))]
    public static ApplicationWizardState ReduceStartApplicationWizardOverAction(ApplicationWizardState state)
        => ApplicationWizardDraft.StartOver(state);
}
