namespace Tabormat.Shared.DTOs;

/// <summary>
/// The signature to save or to preview (D-107). The HTML is sanitized by the server (D-029) and may have at most <see cref="EmailSignatureLimits.MaxLength"/>
/// characters, before and after that; an empty text is a signature of nothing (the e-mails end without one), and the default signature saved as it stands
/// is saved as „the default“, so it keeps following the profile.
/// </summary>
public class EmailSignatureRequest
{
    public string Html { get; set; } = string.Empty;

    public bool IncludeEventBlock { get; set; } = true;
}
