using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Store.CampDetail;

// Load
public record LoadCampDetailAction(Guid CampId);
public record LoadCampDetailSuccessAction(CampDetailResponse Camp);
public record LoadCampDetailFailureAction(string ErrorMessage);

// Quiet reload of the loaded camp (no skeleton): the Přehled tab shows the page's camp, whose counts (new
// applications, occupancy) the other tabs change, so the page reloads it whenever Přehled is shown again (D-063).
public record RefreshCampDetailAction(Guid CampId);
public record RefreshCampDetailSuccessAction(CampDetailResponse Camp);

// Tab navigation
public record SetCampDetailTabAction(string Tab);

// Toggle registration
public record ToggleCampRegistrationAction(Guid CampId, bool IsOpen);
/// <param name="CampId">The camp that was toggled (from <see cref="ToggleCampRegistrationAction"/>).</param>
/// <param name="ReloadedCamp">The camp as stored after the toggle (the server may clear a passed schedule); null when the
/// reload failed.</param>
public record ToggleCampRegistrationSuccessAction(Guid CampId, bool IsRegistrationOpen, CampDetailResponse? ReloadedCamp = null);
/// <param name="Readiness">The conditions the opening did not meet (B-027), when the server refused it for them; the
/// header then lists them instead of a toast.</param>
public record ToggleCampRegistrationFailureAction(string ErrorMessage, Guid? CampId = null, RegistrationReadinessResponse? Readiness = null);

// The conditions of opening the registration (B-027): loaded with the camp, after a toggle and after a refused opening.
public record LoadCampRegistrationReadinessSuccessAction(Guid CampId, RegistrationReadinessResponse Readiness);

// Reset
public record ResetCampDetailAction;
