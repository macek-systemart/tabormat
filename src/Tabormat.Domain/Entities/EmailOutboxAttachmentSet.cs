namespace Tabormat.Domain.Entities;

/// <summary>
/// Přílohy e-mailů v outboxu uložené jednou pro všechny zprávy, které je nesou (hromadný e-mail posílá stejné
/// přílohy každému příjemci). Dispatcher je před předáním brokeru vrátí do zprávy.
/// </summary>
public class EmailOutboxAttachmentSet
{
    public Guid Id { get; set; }

    /// <summary>Serializovaný seznam <c>EmailAttachment</c> (JSON s obsahem v Base64).</summary>
    public string Payload { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }
}
