namespace Tabormat.Frontend.Store;

/// <summary>Helpers for the per-field validation error dictionaries kept in wizard states.</summary>
public static class ValidationErrorMap
{
    /// <summary>
    /// The errors without the given fields: editing a field clears its stale error right away instead of keeping the
    /// red message until the next "Další". Returns the same instance when none of the fields has an error.
    /// </summary>
    public static Dictionary<string, string> Without(this Dictionary<string, string> errors, params string[] fields)
    {
        if (!fields.Any(errors.ContainsKey))
        {
            return errors;
        }

        var copy = new Dictionary<string, string>(errors);
        foreach (var field in fields)
        {
            copy.Remove(field);
        }

        return copy;
    }
}
