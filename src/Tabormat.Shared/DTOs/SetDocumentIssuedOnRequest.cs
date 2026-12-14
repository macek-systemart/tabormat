namespace Tabormat.Shared.DTOs;

/// <summary>The organizer fills in (or corrects) the issue date of an uploaded document at the review (D-138); null removes it.</summary>
public class SetDocumentIssuedOnRequest
{
    public DateTime? IssuedOn { get; set; }
}
