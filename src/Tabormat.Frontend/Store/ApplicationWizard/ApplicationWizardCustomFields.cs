using System.Globalization;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.ApplicationWizard;

/// <summary>
/// How the application wizard reads an organizer's custom field: its active options, the file types it accepts, the key of
/// its error, and the answer as the API takes it and as the review step shows it.
/// </summary>
public static class ApplicationWizardCustomFields
{
    /// <summary>The key of the field's error in <see cref="ApplicationWizardState.ValidationErrors"/>.</summary>
    public static string ValidationKey(Guid customFieldId)
        => $"CustomField_{customFieldId:N}";

    /// <summary>The active options in the organizer's order.</summary>
    public static List<CustomFieldOptionResponse> Options(CustomFieldResponse customField)
        => customField.Options?
            .Where(option => option.IsActive)
            .OrderBy(option => option.SortOrder)
            .ThenBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList()
            ?? new List<CustomFieldOptionResponse>();

    public static string OptionValue(CustomFieldOptionResponse option)
        => !string.IsNullOrWhiteSpace(option.Value) ? option.Value : option.Label;

    /// <summary>The option's label for a stored value; the value itself when the option is unknown.</summary>
    public static string OptionLabel(CustomFieldResponse customField, string value)
        => Options(customField)
            .FirstOrDefault(option => string.Equals(OptionValue(option), value, StringComparison.OrdinalIgnoreCase))
            ?.Label ?? value;

    public static int MaxFileSizeMB(CustomFieldResponse customField)
    {
        var maxFileSize = customField.ValidationMaxFileSizeMB.GetValueOrDefault();
        return maxFileSize > 0 ? maxFileSize : CustomFieldFileDefaults.MaxFileSizeMB;
    }

    // A field without an own list accepts the same default types the API does, so the drop zone hints them and the
    // wizard rejects the rest before the upload instead of failing with the API's 400 after the step is saved.
    public static string[] AcceptedFileTypes(CustomFieldResponse customField)
        => AcceptedFileTypes(customField.ValidationAllowedFileTypes is { Length: > 0 }
            ? customField.ValidationAllowedFileTypes
            : CustomFieldFileDefaults.AllowedFileTypes);

    /// <summary>The types as the file input's <c>accept</c> wants them (".pdf").</summary>
    public static string[] AcceptedFileTypes(IEnumerable<string>? allowedFileTypes)
        => (allowedFileTypes ?? Array.Empty<string>())
            .Where(type => !string.IsNullOrWhiteSpace(type))
            .Select(type => type.StartsWith('.') ? type : $".{type}")
            .ToArray();

    /// <summary>The answer as <c>PUT …/custom-fields</c> takes it; null when there is nothing to send.</summary>
    public static object? RequestValue(ApplicationWizardCustomFieldValue fieldValue)
        => fieldValue.FieldType switch
        {
            CustomFieldType.ShortText or CustomFieldType.LongText or CustomFieldType.Select => string.IsNullOrWhiteSpace(fieldValue.StringValue)
                ? null
                : fieldValue.StringValue.Trim(),
            CustomFieldType.Number => fieldValue.NumberValue,
            CustomFieldType.Date => fieldValue.DateValue?.ToDateTime(TimeOnly.MinValue),
            CustomFieldType.Checkbox => fieldValue.BoolValue,
            CustomFieldType.MultiSelect => fieldValue.MultiSelectValues?
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            _ => null
        };

    /// <summary>The answer as the review step shows it.</summary>
    public static string ReviewValue(CustomFieldResponse customField, ApplicationWizardCustomFieldValue? fieldValue)
    {
        if (fieldValue is null)
        {
            return "Nevyplněno";
        }

        switch (customField.FieldType)
        {
            case CustomFieldType.ShortText:
            case CustomFieldType.LongText:
                return string.IsNullOrWhiteSpace(fieldValue.StringValue) ? "Nevyplněno" : fieldValue.StringValue.Trim();
            case CustomFieldType.Select:
                return string.IsNullOrWhiteSpace(fieldValue.StringValue)
                    ? "Nevyplněno"
                    : OptionLabel(customField, fieldValue.StringValue.Trim());
            case CustomFieldType.Number:
                return fieldValue.NumberValue.HasValue
                    ? fieldValue.NumberValue.Value.ToString("0.##", CultureInfo.GetCultureInfo("cs-CZ"))
                    : "Nevyplněno";
            case CustomFieldType.Date:
                return fieldValue.DateValue.HasValue
                    ? fieldValue.DateValue.Value.ToString("dd.MM.yyyy")
                    : "Nevyplněno";
            case CustomFieldType.Checkbox:
                return fieldValue.BoolValue == true ? "Ano" : "Ne";
            case CustomFieldType.MultiSelect:
            {
                var selectedValues = fieldValue.MultiSelectValues?
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray() ?? Array.Empty<string>();

                if (selectedValues.Length == 0)
                {
                    return "Nevyplněno";
                }

                return string.Join(", ", selectedValues.Select(value => OptionLabel(customField, value)));
            }
            case CustomFieldType.File:
                return string.IsNullOrWhiteSpace(fieldValue.FileName) ? "Nevyplněno" : fieldValue.FileName;
            default:
                return "Nevyplněno";
        }
    }
}
