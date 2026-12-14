using Tabormat.Shared.DTOs;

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
        TermsEnabled = camp.TermsEnabled,
        TermsText = camp.TermsText,
        StartDate = DateOnly.FromDateTime(camp.StartDate),
        EndDate = DateOnly.FromDateTime(camp.EndDate),
        Location = camp.Location,
        Capacity = camp.Capacity,
        MinAge = camp.MinAge,
        MaxAge = camp.MaxAge,
        RequireBirthNumber = camp.RequireBirthNumber,
        ShowCapacity = camp.ShowCapacity,
        AllowWaitlist = camp.AllowWaitlist,
        WaitlistOfferDays = camp.WaitlistOfferDays,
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
        RequireBirthNumber = form.RequireBirthNumber,
        ShowCapacity = form.ShowCapacity,
        AllowWaitlist = form.AllowWaitlist,
        WaitlistOfferDays = form.WaitlistOfferDays,
        TermsEnabled = form.TermsEnabled,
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
        RequireBirthNumber = form.RequireBirthNumber,
        ShowCapacity = form.ShowCapacity,
        AllowWaitlist = form.AllowWaitlist,
        WaitlistOfferDays = form.WaitlistOfferDays,
        TermsEnabled = form.TermsEnabled,
        TermsText = form.TermsText,
        // UpdateCampAsync overwrites the schedule: an untouched time goes back exactly as loaded.
        RegistrationOpenFrom = form.RegistrationOpenFrom,
        RegistrationOpenTo = form.RegistrationOpenTo
    };
}
