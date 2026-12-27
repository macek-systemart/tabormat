using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.CampForm;

/// <summary>The camp form to and from the camp API: one place for every field of the form.</summary>
public static class CampFormMapping
{
    /// <summary>The form values of a loaded camp (the edit page).</summary>
    public static CampFormState WithCamp(this CampFormState form, CampDetailResponse camp) => form with
    {
        Name = camp.Name,
        Description = camp.Description,
        WebsiteUrl = camp.WebsiteUrl,
        EventType = camp.EventType,
        DataProcessingMode = camp.ConsentSettings.DataProcessing ?? ApplicationFieldMode.Required,
        PrivacyPolicyMode = camp.ConsentSettings.PrivacyPolicy ?? ApplicationFieldMode.Required,
        TermsMode = camp.ConsentSettings.Terms ?? (camp.TermsEnabled ? ApplicationFieldMode.Required : ApplicationFieldMode.Hidden),
        CustomConsents = camp.ConsentSettings.Custom ?? [],
        TermsText = camp.TermsText,
        StartDate = DateOnly.FromDateTime(camp.StartDate),
        EndDate = DateOnly.FromDateTime(camp.EndDate),
        Location = camp.Location,
        Capacity = camp.Capacity,
        MinAge = camp.MinAge,
        MaxAge = camp.MaxAge,
        ShowCapacity = camp.ShowCapacity,
        AllowWaitlist = camp.AllowWaitlist,
        WaitlistOfferDays = camp.WaitlistOfferDays,
        FieldModes = FieldModesOf(camp),
        Price = camp.Price,
        Currency = string.IsNullOrEmpty(camp.Currency) ? "CZK" : camp.Currency,
        RegistrationOpenFrom = camp.RegistrationOpenFrom,
        RegistrationOpenTo = camp.RegistrationOpenTo,
        LoadedRegistrationOpenFrom = camp.RegistrationOpenFrom,
        LoadedRegistrationOpenTo = camp.RegistrationOpenTo
    };

    public static CreateCampRequest ToCreateRequest(this CampFormState form) => new()
    {
        Name = form.Name,
        Description = form.Description,
        WebsiteUrl = form.WebsiteUrl,
        EventType = form.EventType,
        StartDate = form.StartDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.MinValue,
        EndDate = form.EndDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.MinValue,
        Location = form.Location,
        Capacity = form.Capacity ?? 0,
        MinAge = form.MinAge,
        MaxAge = form.MaxAge,
        Price = form.Price ?? 0,
        Currency = form.Currency,
        RequireBirthNumber = form.Fields.IsRequired(ApplicationFieldCatalog.ChildBirthNumber),
        FieldSettings = FieldSettingsOf(form),
        CustomFields = form.CustomFields.Select(WithPlace).ToList(),
        ShowCapacity = form.ShowCapacity,
        AllowWaitlist = form.AllowWaitlist,
        WaitlistOfferDays = form.WaitlistOfferDays,
        TermsEnabled = form.TermsMode != ApplicationFieldMode.Hidden,
        ConsentSettings = ConsentSettingsOf(form),
        TermsText = form.TermsText,
        RegistrationOpenFrom = form.RegistrationOpenFrom,
        RegistrationOpenTo = form.RegistrationOpenTo
    };

    public static UpdateCampRequest ToUpdateRequest(this CampFormState form) => new()
    {
        Name = form.Name,
        Description = form.Description,
        WebsiteUrl = form.WebsiteUrl,
        EventType = form.EventType,
        StartDate = form.StartDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.MinValue,
        EndDate = form.EndDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.MinValue,
        Location = form.Location,
        Capacity = form.Capacity ?? 0,
        MinAge = form.MinAge,
        MaxAge = form.MaxAge,
        Price = form.Price ?? 0,
        Currency = form.Currency,
        RequireBirthNumber = form.Fields.IsRequired(ApplicationFieldCatalog.ChildBirthNumber),
        FieldSettings = FieldSettingsOf(form),
        ShowCapacity = form.ShowCapacity,
        AllowWaitlist = form.AllowWaitlist,
        WaitlistOfferDays = form.WaitlistOfferDays,
        TermsEnabled = form.TermsMode != ApplicationFieldMode.Hidden,
        ConsentSettings = ConsentSettingsOf(form),
        TermsText = form.TermsText,
        // UpdateCampAsync overwrites the schedule: an untouched time goes back exactly as loaded.
        RegistrationOpenFrom = form.RegistrationOpenFrom,
        RegistrationOpenTo = form.RegistrationOpenTo
    };

    private static CampConsentSettings ConsentSettingsOf(CampFormState form) => new()
    {
        DataProcessing = form.DataProcessingMode,
        PrivacyPolicy = form.PrivacyPolicyMode,
        Terms = form.TermsMode,
        Custom = form.CustomConsents.ToList()
    };

    // A hidden section answers with hidden fields and the server keeps no settings of them: shown again, they start from
    // the defaults, not all hidden.
    private static Dictionary<string, ApplicationFieldMode> FieldModesOf(CampDetailResponse camp)
    {
        var modes = ApplicationFieldModes.FromResponse(camp.FieldSettings);
        return ApplicationFieldCatalog.All.Where(f => !f.IsLocked).ToDictionary(
            f => f.Key,
            f => f.Section is { } section && modes.IsHidden(section) ? f.DefaultMode : modes[f.Key]);
    }

    // The API refuses a locked field and forgets the fields of a hidden section: neither is sent.
    private static Dictionary<string, ApplicationFieldMode> FieldSettingsOf(CampFormState form) =>
        ApplicationFieldCatalog.All
            .Where(f => !f.IsLocked && (f.Section is null || !form.Fields.IsHidden(f.Section)))
            .ToDictionary(f => f.Key, f => form.FieldModes[f.Key]);

    // The order is the one of the list in the form.
    private static CreateCustomFieldRequest WithPlace(CreateCustomFieldRequest question, int index) => new()
    {
        FieldType = question.FieldType,
        Label = question.Label,
        Description = question.Description,
        IsRequired = question.IsRequired,
        IsSensitive = question.IsSensitive,
        EditableAfterSubmit = question.EditableAfterSubmit,
        SortOrder = index + 1,
        ValidationMinLength = question.ValidationMinLength,
        ValidationMaxLength = question.ValidationMaxLength,
        ValidationRegex = question.ValidationRegex,
        ValidationMinValue = question.ValidationMinValue,
        ValidationMaxValue = question.ValidationMaxValue,
        ValidationMinDate = question.ValidationMinDate,
        ValidationMaxDate = question.ValidationMaxDate,
        ValidationMaxSelectCount = question.ValidationMaxSelectCount,
        ValidationAllowedFileTypes = question.ValidationAllowedFileTypes,
        ValidationMaxFileSizeMB = question.ValidationMaxFileSizeMB,
        Options = question.Options
    };
}
