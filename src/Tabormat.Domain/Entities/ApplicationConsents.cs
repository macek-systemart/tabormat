using Tabormat.Shared.DTOs;

namespace Tabormat.Domain.Entities;

/// <summary>Replaced as a whole on edit. Only a submission appends to the immutable history.</summary>
public sealed record ConsentEvidence(List<ConsentAnswer> Answers, List<ConsentSubmission> Submissions);

public class ApplicationConsents
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public ConsentEvidence? Evidence { get; set; }

    public bool DataProcessingConsent { get; set; }

    public bool CampTermsConsent { get; set; }

    public string? ParentNote { get; set; }

    public DateTime? DataProcessingConsentAt { get; set; }

    /// <summary>The version of the organizer's text of the consent to the processing the parent agreed to (<see cref="OrganizerConsentTexts.DataProcessingVersion"/>); 0 = none.</summary>
    public int DataProcessingConsentVersion { get; set; }

    /// <summary>The wording the parent agreed to, kept with the consent: the organizer may change its text later. Null for a consent from before the texts of the organizer.</summary>
    public string? DataProcessingConsentText { get; set; }

    public DateTime? CampTermsConsentAt { get; set; }

    /// <summary>Znění podmínek tábora v okamžiku souhlasu (pořadatel je může později změnit).</summary>
    public string? CampTermsSnapshot { get; set; }

    public bool OrganizerPrivacyPolicyConsent { get; set; }

    public DateTime? OrganizerPrivacyPolicyConsentAt { get; set; }

    public int OrganizerPrivacyPolicyVersion { get; set; }

    /// <summary>The version of the organizer's text of the confirmation of the privacy policy (<see cref="OrganizerConsentTexts.PrivacyPolicyConsentVersion"/>); 0 = none.</summary>
    public int OrganizerPrivacyPolicyConsentTextVersion { get; set; }

    /// <summary>The wording of the confirmation of the privacy policy the parent agreed to. Null for a consent from before the texts of the organizer.</summary>
    public string? OrganizerPrivacyPolicyConsentText { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Application Application { get; set; } = null!;
}
