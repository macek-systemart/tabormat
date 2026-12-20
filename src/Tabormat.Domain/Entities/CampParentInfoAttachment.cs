namespace Tabormat.Domain.Entities;

/// <summary>A private attachment of an event's instructions, shared by all eligible parents of the event.</summary>
public class CampParentInfoAttachment
{
    public Guid Id { get; set; }
    public Guid CampId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public long Size { get; set; }
    public string StoragePath { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
