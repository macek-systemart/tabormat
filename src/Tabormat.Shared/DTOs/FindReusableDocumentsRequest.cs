namespace Tabormat.Shared.DTOs;

/// <summary>
/// Which earlier documents of the parent fit the required documents of an event (D-140). It is a body, not a query: the name and the date of birth of a child do not belong into an address
/// (logs of a proxy keep it).
/// </summary>
public class FindReusableDocumentsRequest
{
    /// <summary>The event the parent applies to.</summary>
    public Guid CampId { get; set; }

    /// <summary>The application the document is for, when it exists already (its own documents are not offered to it).</summary>
    public Guid? ApplicationId { get; set; }

    public string ChildFirstName { get; set; } = string.Empty;

    public string ChildLastName { get; set; } = string.Empty;

    /// <summary>The date of birth as a calendar day; without one nothing is offered (the name alone does not tell two children apart).</summary>
    public DateTime? ChildDateOfBirth { get; set; }
}
