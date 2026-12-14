namespace Tabormat.Shared.DTOs;

/// <summary>
/// The information for parents of an event (D-123): what to bring, when and where to come, the contact during the event. The HTML is cleaned by the server when it is saved and again when it is
/// given out, so a client may show it as it is (in a frame that runs no script).
/// </summary>
public class CampParentInfoResponse
{
    public Guid CampId { get; set; }

    /// <summary>The name of the event, for the heading of the section.</summary>
    public string CampName { get; set; } = string.Empty;

    /// <summary>The cleaned HTML, or null where the organizer has written nothing.</summary>
    public string? Html { get; set; }
}
