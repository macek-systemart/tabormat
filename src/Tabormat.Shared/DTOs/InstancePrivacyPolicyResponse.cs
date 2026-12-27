namespace Tabormat.Shared.DTOs;

/// <summary>
/// The privacy policy of the organization that runs the instance, as the public page shows it: the organization is the controller of the personal data.
/// Only the policy the organization saved; without one the endpoint answers 404 (<see cref="InstancePrivacyPolicy"/>).
/// </summary>
public class InstancePrivacyPolicyResponse
{
    public string OrganizationName { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;

    public string? RegistrationNotice { get; set; }
    public int RegistrationNoticeVersion { get; set; }

    public int Version { get; set; }

    /// <summary>When the saved policy last changed.</summary>
    public DateTime UpdatedAt { get; set; }
}
