using Tabormat.Shared;

namespace Tabormat.Frontend.Services;

/// <summary>
/// A hint for the editor of the custom fields of an event (D-108, D-113, D-114): a name that talks about an allergy, health, a medicine, a diagnosis or the like is most
/// likely a sensitive value, so a new field with such a name starts with the box "Citlivý údaj" ticked. Only a preset the organizer can untick: after the migration that
/// marked the fields which already existed, the server never guesses from a name again, the flag is what the organizer saved. The words and the way of comparing
/// them (no diacritics, no case, the start of a word) are those of <see cref="SensitiveFieldNames"/>, which the migration shares.
/// </summary>
public static class SensitiveFieldHint
{
    public static bool LooksSensitive(string? label) => SensitiveFieldNames.LooksSensitive(label);
}
