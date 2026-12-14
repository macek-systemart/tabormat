using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Store.CampForm;

/// <summary>
/// A 400 validation problem of the camp API ("errors": field → messages) as messages at the fields of the create and
/// edit wizards, and the first wizard step that has one. Without it the organizer saw only a generic failure and no
/// hint which field to fix.
/// </summary>
public static class CampFormServerErrors
{
    public const string CheckFieldsMessage = "Zkontrolujte zvýrazněná pole.";

    // The same field keys the wizards validate and read their error messages by.
    private static readonly Dictionary<string, int> StepOfField = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Name"] = 0, ["Description"] = 0, ["WebsiteUrl"] = 0, ["TermsText"] = 0,
        ["StartDate"] = 1, ["EndDate"] = 1, ["Location"] = 1, ["RegistrationOpenFrom"] = 1, ["RegistrationOpenTo"] = 1,
        ["Capacity"] = 2, ["MinAge"] = 2, ["MaxAge"] = 2, ["WaitlistOfferDays"] = 2,
        ["Price"] = 3
    };

    public static (Dictionary<string, string> Errors, int Step)? From(ProblemDetails? problem)
    {
        var errors = new Dictionary<string, string>();
        var step = int.MaxValue;

        foreach (var (field, messages) in ApiErrorHandler.GetValidationErrors(problem))
        {
            if (messages.Length == 0 || !StepOfField.TryGetValue(field, out var fieldStep))
                continue;

            var key = StepOfField.Keys.First(k => string.Equals(k, field, StringComparison.OrdinalIgnoreCase));
            errors[key] = messages[0];
            step = Math.Min(step, fieldStep);
        }

        return errors.Count == 0 ? null : (errors, step);
    }
}
