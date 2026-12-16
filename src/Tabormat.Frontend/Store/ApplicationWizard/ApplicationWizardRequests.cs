using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.ApplicationWizard;

/// <summary>What the application wizard sends to the API when the parent submits: one request per step, from the state.</summary>
public static class ApplicationWizardRequests
{
    public static UpsertChildInfoRequest ChildInfo(ApplicationWizardState state)
    {
        return new UpsertChildInfoRequest
        {
            FirstName = state.FirstName.Trim(),
            LastName = state.LastName.Trim(),
            DateOfBirth = state.DateOfBirth?.ToDateTime(TimeOnly.MinValue),
            Gender = state.Gender,
            Nationality = state.Nationality,
            BirthNumber = string.IsNullOrWhiteSpace(state.BirthNumber) ? null : state.BirthNumber.Trim(),
            HealthInsuranceCompanyId = state.HealthInsuranceCompanyId,
            HealthRestrictions = string.IsNullOrWhiteSpace(state.HealthRestrictions) ? null : state.HealthRestrictions.Trim()
        };
    }

    public static UpsertGuardiansRequest Guardians(ApplicationWizardState state)
        => new()
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = state.PrimaryGuardianFirstName.Trim(),
                LastName = state.PrimaryGuardianLastName.Trim(),
                Relationship = state.PrimaryGuardianRelationship,
                Email = state.PrimaryGuardianEmail.Trim(),
                Phone = state.PrimaryGuardianPhone.Trim(),
                Address = string.IsNullOrWhiteSpace(state.PrimaryGuardianAddress) ? null : state.PrimaryGuardianAddress.Trim()
            },
            SecondaryGuardian = state.HasSecondaryGuardian
                ? new SecondaryGuardianRequest
                {
                    FirstName = string.IsNullOrWhiteSpace(state.SecondaryGuardianFirstName) ? null : state.SecondaryGuardianFirstName.Trim(),
                    LastName = string.IsNullOrWhiteSpace(state.SecondaryGuardianLastName) ? null : state.SecondaryGuardianLastName.Trim(),
                    Relationship = state.SecondaryGuardianRelationship,
                    Email = string.IsNullOrWhiteSpace(state.SecondaryGuardianEmail) ? null : state.SecondaryGuardianEmail.Trim(),
                    Phone = string.IsNullOrWhiteSpace(state.SecondaryGuardianPhone) ? null : state.SecondaryGuardianPhone.Trim(),
                    Address = string.IsNullOrWhiteSpace(state.SecondaryGuardianAddress) ? null : state.SecondaryGuardianAddress.Trim()
                }
                : null
        };

    /// <param name="camp">A camp without terms gets <c>CampTermsConsent = false</c> whatever the state holds.</param>
    public static UpsertConsentsRequest Consents(ApplicationWizardState state, CampDetailResponse? camp)
        => new()
        {
            DataProcessingConsent = state.DataProcessingConsent,
            CampTermsConsent = ApplicationWizardValidator.ShowsCampTermsConsent(camp) ? state.CampTermsConsent : false,
            OrganizerPrivacyPolicyConsent = state.OrganizerPrivacyPolicyConsent,
            OrganizerPrivacyPolicyVersion = state.OrganizerPrivacyPolicyVersion,
            DataProcessingVersion = state.DataProcessingVersion,
            PrivacyPolicyConsentTextVersion = state.PrivacyPolicyConsentTextVersion,
            ParentNote = string.IsNullOrWhiteSpace(state.ParentNote) ? null : state.ParentNote.Trim()
        };

    /// <summary>
    /// The answers of the camp's fields; a File field is uploaded on its own and is not part of it. An answer the parent took back goes as null: the server may hold the one from the draft,
    /// and leaving it out would keep it. A field the parent never answered is not sent.
    /// </summary>
    public static UpdateCustomFieldValuesRequest CustomFieldValues(
        ApplicationWizardState state,
        IEnumerable<CustomFieldResponse> customFields)
    {
        var request = new UpdateCustomFieldValuesRequest();

        foreach (var customField in customFields)
        {
            if (customField.FieldType == CustomFieldType.File)
            {
                continue;
            }

            var value = state.CustomFieldValues.TryGetValue(customField.Id, out var fieldValue)
                ? ApplicationWizardCustomFields.RequestValue(fieldValue)
                : null;
            if (value is null && !state.ClearedCustomFieldIds.Contains(customField.Id))
            {
                continue;
            }

            request.Values.Add(new CustomFieldValueItemRequest
            {
                CustomFieldId = customField.Id,
                Value = value
            });
        }

        return request;
    }
}
