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
public record SetCampTermsEnabledAction(bool TermsEnabled);
public record SetCampTermsTextAction(string? TermsText);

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
public record SetCampRequireBirthNumberAction(bool RequireBirthNumber);
public record SetCampShowCapacityAction(bool ShowCapacity);
public record SetCampAllowWaitlistAction(bool AllowWaitlist);
public record SetCampWaitlistOfferDaysAction(int WaitlistOfferDays);

// Step 4: Pricing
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
