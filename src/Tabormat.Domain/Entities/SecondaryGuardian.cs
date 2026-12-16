using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class SecondaryGuardian
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public Relationship? Relationship { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Address { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Application Application { get; set; } = null!;
}
