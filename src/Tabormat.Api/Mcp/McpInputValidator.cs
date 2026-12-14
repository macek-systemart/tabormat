using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The validation of what a tool is called with (D-108, D-113). The REST API gets it from <c>[ApiController]</c>, which an MCP call does not pass through, and
/// the services do not repeat the limits of the DTO attributes (catalog §3, point 5), so a tool that hands an object to a service validates it here first:
/// every DataAnnotations attribute, <see cref="IValidatableObject"/>, and the same for every object inside it and every element of a list inside it
/// (<c>Validator.TryValidateObject</c> alone looks only at the top level). The answer is a Czech sentence for the model, or null when the input is fine.
/// </summary>
public static class McpInputValidator
{
    private const int MaxDepth = 8;

    /// <summary>The first problem of <paramref name="input"/> as text for the model, or null when it is valid. A null input is valid (it has nothing to check).</summary>
    public static string? Validate(object? input)
    {
        var errors = new List<string>();
        Walk(input, string.Empty, 0, new HashSet<object>(ReferenceEqualityComparer.Instance), errors);
        return errors.Count == 0 ? null : "Neplatný vstup: " + errors[0];
    }

    /// <summary>Every problem, in the order they are found (the tests and a tool that wants to report all of them).</summary>
    public static IReadOnlyList<string> ValidateAll(object? input)
    {
        var errors = new List<string>();
        Walk(input, string.Empty, 0, new HashSet<object>(ReferenceEqualityComparer.Instance), errors);
        return errors;
    }

    private static void Walk(object? value, string path, int depth, HashSet<object> seen, List<string> errors)
    {
        if (value is null || IsLeaf(value.GetType()) || !seen.Add(value))
        {
            return;
        }

        // Deeper than any input a tool takes is not validated, so it is refused: a limit that ended the walk quietly would let the part below it through unchecked.
        if (depth > MaxDepth)
        {
            errors.Add($"{(path.Length == 0 ? "vstup" : path)}: struktura je vnořená příliš hluboko (nejvýše {MaxDepth} úrovní).");
            return;
        }

        if (value is IEnumerable list and not IDictionary)
        {
            var index = 0;
            foreach (var element in list)
            {
                Walk(element, $"{path}[{index++}]", depth + 1, seen, errors);
            }

            return;
        }

        var results = new List<ValidationResult>();
        Validator.TryValidateObject(value, new ValidationContext(value), results, validateAllProperties: true);
        foreach (var result in results)
        {
            var members = result.MemberNames.Where(name => !string.IsNullOrEmpty(name)).Select(name => path.Length == 0 ? name : $"{path}.{name}").ToArray();
            errors.Add(members.Length == 0 ? $"{(path.Length == 0 ? "vstup" : path)}: {result.ErrorMessage}" : $"{string.Join(", ", members)}: {result.ErrorMessage}");
        }

        foreach (var property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length != 0 || !property.CanRead || IsLeaf(property.PropertyType))
            {
                continue;
            }

            Walk(property.GetValue(value), path.Length == 0 ? property.Name : $"{path}.{property.Name}", depth + 1, seen, errors);
        }
    }

    private static bool IsLeaf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(Guid) || type == typeof(DateTime)
            || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(DateOnly) || type == typeof(TimeOnly) || type == typeof(Uri)
            || type == typeof(byte[]);
    }
}
