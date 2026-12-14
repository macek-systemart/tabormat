using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// Select and MultiSelect answers are stored as option values (the organizer UI derives the value from the label in
/// lower case), but a person reading an answer - organizer detail, exports, printed application form - must see the
/// organizer's label. An option that no longer exists (the options of a field are replaced on edit) keeps the stored value.
/// </summary>
public static class CustomFieldOptionLabels
{
    public static string Label(CustomField field, string value) =>
        field.Options.FirstOrDefault(option => option.Value == value)?.Label ?? value;

    /// <summary>Labels of the chosen options in the order of the stored values; <c>null</c> when nothing is chosen.</summary>
    public static string[]? Labels(CustomField field, CustomFieldValue value) => field.FieldType switch
    {
        CustomFieldType.Select when !string.IsNullOrEmpty(value.StringValue) => [Label(field, value.StringValue)],
        CustomFieldType.MultiSelect when value.MultiSelectValues is not null =>
            value.MultiSelectValues.Select(v => Label(field, v)).ToArray(),
        _ => null
    };
}
