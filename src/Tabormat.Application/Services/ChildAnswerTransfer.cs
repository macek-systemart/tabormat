using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public static class ChildAnswerTransfer
{
    // Count all definitions, not only answered or non-sensitive ones: an ambiguous label is never a match.
    public static List<ApplicationCustomFieldValueItem> Match(IEnumerable<CustomField> source, IEnumerable<CustomField> target, IEnumerable<CustomFieldValue> answers)
    {
        var oldFields = Unique(source);
        var values = answers.ToDictionary(a => a.CustomFieldId);
        var result = new List<ApplicationCustomFieldValueItem>();
        foreach (var (label, field) in Unique(target))
        {
            if (!oldFields.TryGetValue(label, out var old) || old.IsSensitive || field.IsSensitive || old.FieldType != field.FieldType
                || !values.TryGetValue(old.Id, out var answer)) continue;

            var item = new ApplicationCustomFieldValueItem { CustomFieldId = field.Id, CustomFieldLabel = field.Label, FieldType = field.FieldType };
            object? value = field.FieldType switch
            {
                CustomFieldType.ShortText or CustomFieldType.LongText => item.StringValue = answer.StringValue?.Trim(),
                CustomFieldType.Number => item.NumberValue = answer.NumberValue,
                CustomFieldType.Date => item.DateValue = answer.DateValue?.Date,
                CustomFieldType.Select => item.StringValue = MapOption(old, field, answer.StringValue),
                CustomFieldType.MultiSelect => item.MultiSelectValues = MapOptions(old, field, answer.MultiSelectValues),
                _ => null
            };
            if (value is not (null or "") && CustomFieldValueService.ValidateFieldValue(field, value) is null) result.Add(item);
        }
        return result;
    }

    private static string Key(string label) => string.Join(' ', label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    private static Dictionary<string, CustomField> Unique(IEnumerable<CustomField> fields) => fields.GroupBy(f => Key(f.Label))
        .Where(g => g.Key.Length > 0 && g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());

    // The application stores option.Value, not the database primary key. Never carry that wire value across events.
    private static string? MapOption(CustomField source, CustomField target, string? value)
    {
        if (value is null || source.Options.Where(o => o.Value == value).ToArray() is not [{ IsActive: true } old]) return null;
        var label = Key(old.Label);
        if (label.Length == 0 || source.Options.Count(o => Key(o.Label) == label) != 1
            || target.Options.Where(o => Key(o.Label) == label).ToArray() is not [{ IsActive: true } option]
            || target.Options.Count(o => o.Value == option.Value) != 1) return null;
        return option.Value;
    }

    private static string[]? MapOptions(CustomField source, CustomField target, string[]? values)
    {
        if (values is not { Length: > 0 }) return null;
        var mapped = new List<string>();
        foreach (var value in values)
        {
            if (MapOption(source, target, value) is not { Length: > 0 } option || mapped.Contains(option)) return null;
            mapped.Add(option);
        }
        return mapped.ToArray();
    }

    public static bool IsValid(CustomField field, CustomFieldValue answer) => CustomFieldValueService.ValidateFieldValue(field, field.FieldType switch
    {
        CustomFieldType.ShortText or CustomFieldType.LongText or CustomFieldType.Select => answer.StringValue,
        CustomFieldType.Number => answer.NumberValue,
        CustomFieldType.Date => answer.DateValue,
        CustomFieldType.MultiSelect => answer.MultiSelectValues,
        _ => null
    }) is null;
}
