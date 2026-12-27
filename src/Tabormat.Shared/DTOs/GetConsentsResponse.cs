namespace Tabormat.Shared.DTOs;

public class GetConsentsResponse
{
    public Guid Id { get; set; }
    public Guid ApplicationId { get; set; }
    public bool DataProcessingConsent { get; set; }
    public bool CampTermsConsent { get; set; }
    [SensitiveData]
    public string? ParentNote { get; set; }
    public DateTime? DataProcessingConsentAt { get; set; }
    public DateTime? CampTermsConsentAt { get; set; }
    public bool OrganizerPrivacyPolicyConsent { get; set; }
    public DateTime? OrganizerPrivacyPolicyConsentAt { get; set; }
    public int OrganizerPrivacyPolicyVersion { get; set; }
    public int DataProcessingConsentVersion { get; set; }
    /// <summary>The wording of the consent to the processing the parent agreed to (null for a consent from before the texts of the organizer).</summary>
    public string? DataProcessingConsentText { get; set; }
    public int OrganizerPrivacyPolicyConsentTextVersion { get; set; }
    /// <summary>The wording of the confirmation of the privacy policy the parent agreed to (null for a consent from before the texts of the organizer).</summary>
    public string? OrganizerPrivacyPolicyConsentText { get; set; }

    public string? CampTermsSnapshot { get; set; }
    public string? ConsentFingerprint { get; set; }
    public List<ConsentAnswer> Answers { get; set; } = [];
    public List<ConsentSubmission> Submissions { get; set; } = [];
}
