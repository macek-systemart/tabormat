using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Shared.ApplicationFieldCatalog;

namespace Tabormat.Frontend.Store.ApplicationWizard;

public sealed record ChooseChildProfileAction(ChildProfileDto Child, ChildPrefillResponse Prefill, ApplicationFieldModes Fields,
    IReadOnlyList<CustomFieldResponse> Questions, bool DocumentsConfirmed);

public static class ApplicationWizardProfile
{
    public static bool CanChoose(ApplicationWizardState state) => state.Profile is null && !state.HasSavedChild
        && string.IsNullOrWhiteSpace(state.FirstName) && string.IsNullOrWhiteSpace(state.LastName)
        && state.DateOfBirth is null && state.Gender is null && string.IsNullOrWhiteSpace(state.BirthNumber)
        && state.HealthInsuranceCompanyId is null && string.IsNullOrWhiteSpace(state.HealthInsuranceCompanyOther)
        && string.IsNullOrWhiteSpace(state.HealthRestrictions);

    // GET custom-fields also returns a placeholder for every question the draft has never answered.
    public static bool CanImportAnswer(ApplicationWizardState state, ApplicationCustomFieldValueItem answer, IReadOnlyList<CustomFieldResponse> questions)
    {
        var question = questions.FirstOrDefault(q => q.Id == answer.CustomFieldId);
        return question is not null && !question.IsSensitive && !answer.IsSensitive && question.FieldType == answer.FieldType
            && question.FieldType is not (CustomFieldType.File or CustomFieldType.Checkbox)
            && !state.ClearedCustomFieldIds.Contains(question.Id)
            && (!state.CustomFieldValues.TryGetValue(question.Id, out var saved) || ApplicationWizardCustomFields.RequestValue(saved) is null);
    }

    public static ApplicationWizardState Apply(ApplicationWizardState state, ChooseChildProfileAction action)
    {
        if (!CanChoose(state) || (state.HasFiles && !action.DocumentsConfirmed)) return state;
        var (child, prefill, fields, questions, confirmed) = action;
        var imported = new List<string> { ChildFirstName, ChildLastName };
        bool Use(string key, bool present)
        {
            if (!present || fields.IsHidden(key)) return false;
            imported.Add(key);
            return true;
        }

        var nationality = Use(ChildNationality, !string.IsNullOrWhiteSpace(child.Nationality)) ? child.Nationality! : state.Nationality;
        var sensitive = prefill.SourceApplicationId.HasValue ? prefill.Sensitive : null;
        var keepInsurance = Use(ChildInsurance, sensitive?.HealthInsuranceCompany is not null || !string.IsNullOrWhiteSpace(sensitive?.HealthInsuranceCompanyOther));
        var birthNumber = Use(ChildBirthNumber, !string.IsNullOrWhiteSpace(sensitive?.BirthNumber)) ? sensitive!.BirthNumber : null;
        var birth = child.DateOfBirth;
        if (ApplicationFieldRules.DerivesDateOfBirth(fields, nationality, birthNumber)
            && ApplicationWizardValidator.DateOfBirthFromBirthNumber(birthNumber!) is { } derived)
            birth = derived.ToDateTime(TimeOnly.MinValue);

        var answers = new Dictionary<Guid, ApplicationWizardCustomFieldValue>(state.CustomFieldValues);
        var importedAnswers = new List<Guid>();
        foreach (var answer in prefill.Answers)
        {
            if (prefill.SourceApplicationId is null || !CanImportAnswer(state, answer, questions)) continue;
            answers[answer.CustomFieldId] = ApplicationWizardDraft.Answer(answer, answer.FieldType);
            importedAnswers.Add(answer.CustomFieldId);
        }

        return state with
        {
            Profile = new ChildProfileSelection
            {
                ChildProfileId = child.Id, DocumentsConfirmed = confirmed,
                ConfirmedDraftVersion = confirmed ? state.DraftVersion : null,
                SourceApplicationId = importedAnswers.Count > 0 || sensitive is not null ? prefill.SourceApplicationId : null
            },
            ProfileConfirmed = false,
            FirstName = child.FirstName,
            LastName = child.LastName,
            Nationality = nationality,
            Gender = Use(ChildGender, child.Gender.HasValue) ? child.Gender : null,
            DateOfBirth = Use(ChildDateOfBirth, birth.HasValue) ? DateOnly.FromDateTime(birth!.Value) : null,
            BirthNumber = birthNumber,
            HealthInsuranceCompanyId = keepInsurance ? sensitive?.HealthInsuranceCompany?.Id : null,
            HealthInsuranceCompanyOther = keepInsurance ? sensitive?.HealthInsuranceCompanyOther : null,
            HealthRestrictions = Use(ChildHealthRestrictions, !string.IsNullOrWhiteSpace(sensitive?.HealthRestrictions)) ? sensitive!.HealthRestrictions : null,
            CustomFieldValues = answers,
            ImportedFields = imported,
            ImportedAnswers = importedAnswers,
            DataProcessingConsent = false,
            CampTermsConsent = false,
            OrganizerPrivacyPolicyConsent = false
        };
    }
}
