namespace Tabormat.Domain.Entities;

public class OrganizerPrivacyPolicy
{
    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    public string Content { get; set; } = string.Empty;

    public int Version { get; set; } = 1;

    public string? RegistrationNotice { get; set; }
    public int RegistrationNoticeVersion { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Organizer Organizer { get; set; } = null!;
}
