namespace Tabormat.Shared.DTOs;

public class CampPrivacyInfoResponse
{
    public string OrganizerPrivacyPolicyContent { get; set; } = string.Empty;

    public int OrganizerPrivacyPolicyVersion { get; set; }

    public string OrganizerName { get; set; } = string.Empty;

    /// <summary>The organizer's text of the consent to the processing a parent ticks in the wizard; null while the organizer has not written its consent texts.</summary>
    public string? DataProcessingText { get; set; }

    public int DataProcessingVersion { get; set; }

    /// <summary>The organizer's text of the confirmation of its privacy policy; null while the organizer has not written its consent texts.</summary>
    public string? PrivacyPolicyConsentText { get; set; }

    public int PrivacyPolicyConsentTextVersion { get; set; }

    /// <summary>Null only if active wording is missing; an empty set still has a fingerprint.</summary>
    public string? ConsentFingerprint { get; set; }
    public List<ConsentDefinition> Definitions { get; set; } = [];
}
