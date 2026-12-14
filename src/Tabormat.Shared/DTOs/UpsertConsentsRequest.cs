namespace Tabormat.Shared.DTOs;

public class UpsertConsentsRequest
{
    public bool DataProcessingConsent { get; set; }

    public bool CampTermsConsent { get; set; }

    public string? ParentNote { get; set; }

    public bool OrganizerPrivacyPolicyConsent { get; set; }

    public int OrganizerPrivacyPolicyVersion { get; set; }

    /// <summary>The version of the organizer's text of the consent to the processing the parent was shown; only the current one is accepted.</summary>
    public int DataProcessingVersion { get; set; }

    /// <summary>The version of the organizer's text of the confirmation of the privacy policy the parent was shown; only the current one is accepted.</summary>
    public int PrivacyPolicyConsentTextVersion { get; set; }
}
