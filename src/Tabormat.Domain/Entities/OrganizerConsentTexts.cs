namespace Tabormat.Domain.Entities;

/// <summary>
/// The wording of what a parent confirms in an application, written by the organizer (the controller of the personal data): the consent to the processing
/// of personal data (which also carries the explicit consent to the health data of the child), the confirmation of the privacy policy and the consent that a
/// minor child leaves without an accompanying adult. Tabormat ships no wording: the row does not exist until the organizer saves it, and the registration
/// does not open without it (<c>RegistrationCondition.ConsentTexts</c>). Each text has its own version, raised only when its wording changes; a consent stores
/// the version and the wording the parent saw, so a later change keeps what a sent application agreed to.
/// </summary>
public class OrganizerConsentTexts
{
    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    public string DataProcessingText { get; set; } = string.Empty;

    public int DataProcessingVersion { get; set; }

    public string PrivacyPolicyConsentText { get; set; } = string.Empty;

    public int PrivacyPolicyConsentVersion { get; set; }

    public string SelfDepartureText { get; set; } = string.Empty;

    public int SelfDepartureVersion { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Organizer Organizer { get; set; } = null!;
}
