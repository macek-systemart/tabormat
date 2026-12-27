using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.CampForm;

// Step navigation
public record SetCampFormStepAction(int Step);
public record CampFormNextStepAction;
public record CampFormPreviousStepAction;

// Step 1: Basic Info
public record SetCampNameAction(string Name);
public record SetCampDescriptionAction(string? Description);
public record SetCampWebsiteUrlAction(string? WebsiteUrl);
public record SetCampEventTypeAction(Tabormat.Shared.Enums.EventType EventType);

// Step 2: Dates & Logistics
public record SetCampStartDateAction(DateOnly? StartDate);
public record SetCampEndDateAction(DateOnly? EndDate);
public record SetCampLocationAction(string? Location);
public record SetCampRegistrationOpenFromAction(DateTime? RegistrationOpenFrom);
public record SetCampRegistrationOpenToAction(DateTime? RegistrationOpenTo);

// Step 3: Audience & Capacity
public record SetCampCapacityAction(int? Capacity);
public record SetCampMinAgeAction(int? MinAge);
public record SetCampMaxAgeAction(int? MaxAge);
public record SetCampShowCapacityAction(bool ShowCapacity);
public record SetCampAllowWaitlistAction(bool AllowWaitlist);
public record SetCampWaitlistOfferDaysAction(int WaitlistOfferDays);

// Step 4: Application
public record SetCampConsentModeAction(string Key, ApplicationFieldMode Mode);
public record SetCampTermsTextAction(string? TermsText);
public record SetCampCustomConsentsAction(IReadOnlyList<CampCustomConsent> Consents);
public record SetCampConsentTextsAction(Guid? CampId, OrganizerConsentTextsResponse? Texts);
public record SetCampFieldModeAction(string Key, Tabormat.Shared.Enums.ApplicationFieldMode Mode);
// The questions of a new camp (one of an edited camp is saved at once and never comes here), by their place in the list.
public record AddCampCustomFieldAction(Tabormat.Shared.DTOs.CreateCustomFieldRequest Question);
public record ChangeCampCustomFieldAction(int Index, Tabormat.Shared.DTOs.CreateCustomFieldRequest Question);
public record RemoveCampCustomFieldAction(int Index);
public record MoveCampCustomFieldAction(int Index, int To);

// Step 5: Pricing
public record SetCampPriceAction(decimal? Price);
public record SetCampCurrencyAction(string Currency);

// Validation
public record SetValidationErrorsAction(Dictionary<string, string> Errors);
public record ClearValidationErrorsAction;

// Reset: each page starts with an empty form.
public record ResetCampFormAction;

// What still blocks opening the registration (B-027), shown on the last step. Create asks for the organizer (no camp
// yet), edit for its camp. The answer carries the camp it was asked for: a late answer for another form is dropped.
public record LoadCampFormReadinessAction(Guid? CampId, Guid? OrganizerId);
public record LoadCampFormReadinessSuccessAction(Guid? CampId, Tabormat.Shared.DTOs.RegistrationReadinessResponse Readiness);
