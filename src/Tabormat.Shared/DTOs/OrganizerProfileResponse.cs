namespace Tabormat.Shared.DTOs;

public class OrganizerProfileResponse
{
    public Guid OrganizerId { get; set; }
    public string OrganizationName { get; set; } = string.Empty;
    public string? ShortName { get; set; }
    public string? Website { get; set; }
    public string ContactEmail { get; set; } = string.Empty;
    public string? ContactPhone { get; set; }
    public string? LogoUrl { get; set; }

    /// <summary>The brand color <c>#RRGGBB</c>; null = none.</summary>
    public string? BrandColor { get; set; }
    public BillingInfoResponse? BillingInfo { get; set; }
    public bool IsVatPayer { get; set; }
}
