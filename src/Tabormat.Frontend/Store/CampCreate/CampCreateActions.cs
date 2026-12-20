using Tabormat.Frontend.Store.CampForm;

namespace Tabormat.Frontend.Store.CampCreate;

// The form itself (fields, steps, validation, reset) is Store/CampForm; creating the camp is what this page adds.

// Submit. The result applies only to the form that is still creating a camp (D-065): a late answer after the organizer
// left for another camp form (which reset or loaded the shared state) is dropped by the reducers.
public record SubmitCampAction(CampMediaDraft? Media = null);
public record SubmitCampSuccessAction(Guid CampId);
/// <param name="FieldErrors">The server's messages at the fields, shown on <paramref name="Step"/> (the first step with one).</param>
public record SubmitCampFailureAction(string ErrorMessage, Dictionary<string, string>? FieldErrors = null, int? Step = null);
