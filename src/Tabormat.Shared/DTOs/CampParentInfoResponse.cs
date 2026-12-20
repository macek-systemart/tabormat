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

    /// <summary>Whether to offer controls to change the instructions and their attachments.</summary>
    public bool CanEdit { get; set; }

    /// <summary>The cleaned HTML, or null where the organizer has written nothing.</summary>
    public string? Html { get; set; }

    /// <summary>Available even when the text is empty. Download requires a new access check.</summary>
    public List<CampParentInfoAttachmentResponse> Attachments { get; set; } = [];
}

public class CampParentInfoAttachmentResponse
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public long Size { get; set; }
}
