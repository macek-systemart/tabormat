using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class PrimaryGuardian
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;

    public Relationship? Relationship { get; set; }

    public string Email { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;

    public string? Address { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Application Application { get; set; } = null!;
}
