using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>The limits of each consent text of the organizer (characters, after trimming for the minimum).</summary>
public static class OrganizerConsentTextsLimits
{
    public const int MinLength = 10;

    public const int MaxLength = 4000;
}

/// <summary>
/// The consent texts of the organizer as a parent confirms them in an application (<c>api/organizers/{id}/consent-texts</c>). Tabormat ships no wording:
/// an organizer that has saved none gets empty texts with version 0 and <see cref="IsComplete"/> false.
/// </summary>
public class OrganizerConsentTextsResponse
{
    /// <summary>The consent to the processing of personal data, including the explicit consent to the health data of the child.</summary>
    public string DataProcessingText { get; set; } = string.Empty;

    public int DataProcessingVersion { get; set; }

    /// <summary>What the parent confirms about the privacy policy of the organizer.</summary>
    public string PrivacyPolicyConsentText { get; set; } = string.Empty;

    public int PrivacyPolicyConsentVersion { get; set; }

    /// <summary>The consent that a minor child leaves without an accompanying adult (the card of the transport of the application).</summary>
    public string SelfDepartureText { get; set; } = string.Empty;

    public int SelfDepartureVersion { get; set; }

    /// <summary>Null while nothing has been saved.</summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>All three texts are saved: the condition of opening the registration (<c>RegistrationCondition.ConsentTexts</c>).</summary>
    public bool IsComplete { get; set; }
}

/// <summary>All three texts at once; a text whose wording did not change keeps its version.</summary>
public class UpdateOrganizerConsentTextsRequest
{
    [Required(ErrorMessage = "Vyplňte text souhlasu se zpracováním osobních údajů.")]
    [StringLength(OrganizerConsentTextsLimits.MaxLength, ErrorMessage = "Text souhlasu se zpracováním osobních údajů smí mít nejvýše 4 000 znaků.")]
    public string DataProcessingText { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vyplňte text potvrzení zásad ochrany osobních údajů.")]
    [StringLength(OrganizerConsentTextsLimits.MaxLength, ErrorMessage = "Text potvrzení zásad ochrany osobních údajů smí mít nejvýše 4 000 znaků.")]
    public string PrivacyPolicyConsentText { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vyplňte text souhlasu se samostatným odjezdem dítěte.")]
    [StringLength(OrganizerConsentTextsLimits.MaxLength, ErrorMessage = "Text souhlasu se samostatným odjezdem dítěte smí mít nejvýše 4 000 znaků.")]
    public string SelfDepartureText { get; set; } = string.Empty;
}
