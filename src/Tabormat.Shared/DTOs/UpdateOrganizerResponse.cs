namespace Tabormat.Shared.DTOs;

public class UpdateOrganizerResponse
{
    public Guid OrganizerId { get; set; }
    public string OrganizationName { get; set; } = string.Empty;
    public string? ShortName { get; set; }
    public string? Website { get; set; }
    public string ContactEmail { get; set; } = string.Empty;
    public string? ContactPhone { get; set; }
    public string? BrandColor { get; set; }
}
