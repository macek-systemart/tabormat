using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Store.CampEdit;

// The form itself (fields, steps, validation, reset) is Store/CampForm; loading, saving and deleting the camp is what
// this page adds.

// Load camp data
public record LoadCampEditAction(Guid CampId);
public record LoadCampEditSuccessAction(CampDetailResponse Camp);
public record LoadCampEditFailureAction(string ErrorMessage);

// Photo: after an upload only the PhotoUrl is refreshed – a full LoadCampEditSuccess would overwrite unsaved edits.
public record RefreshCampEditPhotoAction(Guid CampId);
public record SetEditCampPhotoUrlAction(string? PhotoUrl, CampMediaResponse? Media = null, Guid? CampId = null);

// Update. The results carry the camp: a late answer after the organizer left for another camp form (which reset or loaded
// the shared state) is dropped by the reducers (D-065).
public record UpdateCampAction(Guid CampId);
public record UpdateCampSuccessAction(Guid CampId);
/// <param name="FieldErrors">The server's messages at the fields, shown on <paramref name="Step"/> (the first step with one).</param>
public record UpdateCampFailureAction(Guid CampId, string ErrorMessage, Dictionary<string, string>? FieldErrors = null, int? Step = null);

// Delete
public record DeleteCampAction(Guid CampId);
public record DeleteCampSuccessAction(Guid CampId);
public record DeleteCampFailureAction(Guid CampId, string ErrorMessage);
