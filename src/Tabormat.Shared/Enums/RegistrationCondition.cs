using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>
/// A condition of opening a camp's registration (B-027). The same conditions decide the manual and the scheduled opening
/// (<c>RegistrationOpeningGuard</c>, D-019).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RegistrationCondition>))]
public enum RegistrationCondition
{
    /// <summary>The organizer's privacy policy has a text.</summary>
    PrivacyPolicy,

    /// <summary>The organizer has saved all three consent texts a parent confirms (Tabormat ships no wording).</summary>
    ConsentTexts
}
