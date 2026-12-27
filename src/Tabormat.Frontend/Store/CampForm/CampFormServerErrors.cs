using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Store.CampForm;

/// <summary>
/// A 400 validation problem of the camp API ("errors": field → messages) as messages at the fields of the create and
/// edit wizards, and the first wizard step that has one. Without it the organizer saw only a generic failure and no
/// hint which field to fix. A refused question of the organizer stands at the list of them, with its name in the message.
/// </summary>
public static class CampFormServerErrors
{
    public const string CheckFieldsMessage = "Zkontrolujte zvýrazněná pole.";

    /// <summary>The key of the message at the organizer's own questions of a new camp.</summary>
    public const string CustomFields = "CustomFields";

    // How the API starts the message of a question it refused; it answers with the sentence alone, without a field.
    private const string RefusedQuestion = "Vlastní pole „";

    // The same field keys the wizards validate and read their error messages by.
    private static readonly Dictionary<string, int> StepOfField = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Name"] = CampFormStep.BasicInfo, ["Description"] = CampFormStep.BasicInfo,
        ["WebsiteUrl"] = CampFormStep.BasicInfo, ["TermsText"] = CampFormStep.Application,
        ["ConsentSettings"] = CampFormStep.Application,
        ["StartDate"] = CampFormStep.Dates, ["EndDate"] = CampFormStep.Dates, ["Location"] = CampFormStep.Dates,
        ["RegistrationOpenFrom"] = CampFormStep.Dates, ["RegistrationOpenTo"] = CampFormStep.Dates,
        ["Capacity"] = CampFormStep.Audience, ["MinAge"] = CampFormStep.Audience, ["MaxAge"] = CampFormStep.Audience,
        ["WaitlistOfferDays"] = CampFormStep.Audience,
        [CustomFields] = CampFormStep.Application,
        ["Price"] = CampFormStep.Pricing
    };

    public static (Dictionary<string, string> Errors, int Step)? From(ProblemDetails? problem)
    {
        var errors = new Dictionary<string, string>();
        var step = int.MaxValue;

        if (problem is not null && ApiServerError.FromProblemDetails(problem) is { } sentence
            && sentence.StartsWith(RefusedQuestion, StringComparison.Ordinal))
        {
            return (new Dictionary<string, string> { [CustomFields] = sentence }, CampFormStep.Application);
        }

        foreach (var (name, messages) in ApiErrorHandler.GetValidationErrors(problem))
        {
            // "CustomFields[2].Label" is an error of the list.
            var field = name.Split('[', '.')[0];
            if (messages.Length == 0 || !StepOfField.TryGetValue(field, out var fieldStep))
                continue;

            var key = StepOfField.Keys.First(k => string.Equals(k, field, StringComparison.OrdinalIgnoreCase));
            errors[key] = messages[0];
            step = Math.Min(step, fieldStep);
        }

        return errors.Count == 0 ? null : (errors, step);
    }
}
