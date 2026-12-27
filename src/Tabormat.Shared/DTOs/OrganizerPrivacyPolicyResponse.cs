namespace Tabormat.Shared.DTOs;

public class OrganizerPrivacyPolicyResponse
{
    public string Content { get; set; } = string.Empty;

    public string? RegistrationNotice { get; set; }
    public int RegistrationNoticeVersion { get; set; }

    /// <summary>0 = the organizer has not saved a policy yet (Content is empty).</summary>
    public int Version { get; set; }

    /// <summary>Null when no policy has been saved yet.</summary>
    public DateTime? UpdatedAt { get; set; }
}
