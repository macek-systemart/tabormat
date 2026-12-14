using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class ReviewDocumentRequest
{
    [EnumDataType(typeof(ApplicationDocumentStatus), ErrorMessage = "Neplatný stav. Povolené hodnoty: Approved, Rejected.")]
    public ApplicationDocumentStatus NewStatus { get; set; }

    [MaxLength(500)]
    public string? Comment { get; set; }

    /// <summary>
    /// Approve a document whose validity ends before the end of the event anyway (D-138): an explicit act of the organizer that is recorded with the document and shown as a label.
    /// Without it the approval of such a document is refused. Ignored for a rejection.
    /// </summary>
    public bool AcceptInvalid { get; set; }
}
