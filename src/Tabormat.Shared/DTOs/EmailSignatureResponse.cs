namespace Tabormat.Shared.DTOs;

/// <summary>
/// The signature of the e-mails an organizer sends to parents (D-107). <see cref="Html"/> is what the editor shows: the saved signature, or the default one
/// built from the profile and the billing details while none is saved (<see cref="IsDefault"/>), always sanitized.
/// </summary>
public class EmailSignatureResponse
{
    public string Html { get; set; } = string.Empty;

    /// <summary>No signature of the organizer's own is saved: the default one is used, and it follows the profile when that changes.</summary>
    public bool IsDefault { get; set; }

    /// <summary>The block of the event (name, term, place, address, phone) stands above the signature of an e-mail that belongs to an event.</summary>
    public bool IncludeEventBlock { get; set; }

    /// <summary>The absolute public address of the organizer's logo for the editor's „Vložit logo“; null while the organizer has no logo.</summary>
    public string? LogoUrl { get; set; }
}
