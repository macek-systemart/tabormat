using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.ApplicationWizard;

/// <summary>
/// What the application wizard sends to the API when the parent submits: one request per step, from the state. A field the
/// camp does not ask for goes empty, whatever a draft from the time it did holds.
/// </summary>
public static class ApplicationWizardRequests
{
    public static UpsertChildInfoRequest ChildInfo(ApplicationWizardState state, ApplicationFieldModes fields) => new()
    {
        Profile = state.Profile,
        FirstName = state.FirstName.Trim(),
        LastName = state.LastName.Trim(),
        DateOfBirth = fields.IsHidden(ApplicationFieldCatalog.ChildDateOfBirth) ? null : state.DateOfBirth?.ToDateTime(TimeOnly.MinValue),
        Gender = fields.IsHidden(ApplicationFieldCatalog.ChildGender) ? null : state.Gender,
        Nationality = ApplicationWizardFields.Nationality(state, fields),
        BirthNumber = fields.IsHidden(ApplicationFieldCatalog.ChildBirthNumber) ? null : TextOrNull(state.BirthNumber),
        HealthInsuranceCompanyId = fields.IsHidden(ApplicationFieldCatalog.ChildInsurance) ? null : state.HealthInsuranceCompanyId,
        HealthInsuranceCompanyOther = fields.IsHidden(ApplicationFieldCatalog.ChildInsurance) || state.HealthInsuranceCompanyId.HasValue ? null : TextOrNull(state.HealthInsuranceCompanyOther),
        HealthRestrictions = fields.IsHidden(ApplicationFieldCatalog.ChildHealthRestrictions) ? null : TextOrNull(state.HealthRestrictions)
    };

    public static UpsertGuardiansRequest Guardians(ApplicationWizardState state, ApplicationFieldModes fields) => new()
    {
        PrimaryGuardian = !fields.HasPrimaryGuardian
            ? null
            : new PrimaryGuardianRequest
            {
                FirstName = fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianName) ? string.Empty : state.PrimaryGuardianFirstName.Trim(),
                LastName = fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianName) ? string.Empty : state.PrimaryGuardianLastName.Trim(),
                Relationship = fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianRelationship) ? null : state.PrimaryGuardianRelationship,
                Email = state.PrimaryGuardianEmail.Trim(),
                Phone = fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianPhone) ? string.Empty : state.PrimaryGuardianPhone.Trim(),
                Address = fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianAddress) ? null : TextOrNull(state.PrimaryGuardianAddress)
            },
        SecondaryGuardian = ApplicationWizardFields.FillsSecondaryGuardian(state, fields)
            ? new SecondaryGuardianRequest
            {
                FirstName = TextOrNull(state.SecondaryGuardianFirstName),
                LastName = TextOrNull(state.SecondaryGuardianLastName),
                Relationship = state.SecondaryGuardianRelationship,
                Email = fields.IsHidden(ApplicationFieldCatalog.SecondaryGuardianEmail) ? null : TextOrNull(state.SecondaryGuardianEmail),
                Phone = fields.IsHidden(ApplicationFieldCatalog.SecondaryGuardianPhone) ? null : TextOrNull(state.SecondaryGuardianPhone),
                Address = fields.IsHidden(ApplicationFieldCatalog.SecondaryGuardianAddress) ? null : TextOrNull(state.SecondaryGuardianAddress)
            }
            : null
    };

    private static string? TextOrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // The fingerprint and every answer come from the same set of definitions the parent saw.
    public static UpsertConsentsRequest Consents(ApplicationWizardState state, CampDetailResponse? camp, CampPrivacyInfoResponse info)
    {
        var processing = info.Definitions.FirstOrDefault(d => d.Key == ConsentKeys.DataProcessing);
        var policy = info.Definitions.FirstOrDefault(d => d.Key == ConsentKeys.PrivacyPolicy);
        return new()
        {
            ConsentFingerprint = info.ConsentFingerprint,
            DataProcessingConsent = processing is not null && state.AcceptedConsents.Contains(processing.Key),
            DataProcessingVersion = processing?.Version ?? 0,
            OrganizerPrivacyPolicyConsent = policy is not null && state.AcceptedConsents.Contains(policy.Key),
            OrganizerPrivacyPolicyVersion = policy?.PolicyVersion ?? 0,
            PrivacyPolicyConsentTextVersion = policy?.Version ?? 0,
            CampTermsConsent = info.Definitions.Any(d => d.Key == ConsentKeys.Terms) && state.AcceptedConsents.Contains(ConsentKeys.Terms),
            CustomAnswers = info.Definitions.Where(d => Guid.TryParse(d.Key, out _))
                .ToDictionary(d => d.Key, d => state.AcceptedConsents.Contains(d.Key)),
            ParentNote = ApplicationFieldModes.FromResponse(camp?.FieldSettings).IsHidden(ApplicationFieldCatalog.ParentNote)
                ? null
                : TextOrNull(state.ParentNote)
        };
    }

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
