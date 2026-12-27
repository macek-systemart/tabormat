namespace Tabormat.Domain.Entities;

/// <summary>Append-only. An event pins the revision ID, not the latest version of the template.</summary>
public sealed class OrganizerConsentRevision
{
    public Guid Id { get; init; }
    public Guid OrganizerId { get; init; }
    public Guid TemplateId { get; init; }
    public int Version { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Text { get; init; }
    public DateTime CreatedAt { get; init; }
}
