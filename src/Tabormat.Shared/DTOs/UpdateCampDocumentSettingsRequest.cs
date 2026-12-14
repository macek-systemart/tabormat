namespace Tabormat.Shared.DTOs;

/// <summary>The organizer switches the confirmation of a received document on or off for the event (D-139).</summary>
public class UpdateCampDocumentSettingsRequest
{
    public bool SendDocumentReceivedEmail { get; set; }
}
