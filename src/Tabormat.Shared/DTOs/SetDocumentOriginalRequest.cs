using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>The organizer records where the paper original of a document is (D-141): the times are taken from the clock of the server, never from the caller.</summary>
public class SetDocumentOriginalRequest
{
    [EnumDataType(typeof(DocumentOriginalState))]
    public DocumentOriginalState State { get; set; }
}
