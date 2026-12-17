using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class UpsertGuardiansResponse
{
    public PrimaryGuardianResponse? PrimaryGuardian { get; set; }

    public SecondaryGuardianResponse? SecondaryGuardian { get; set; }
}

public class PrimaryGuardianResponse
{
    public Guid Id { get; set; }
    public Guid ApplicationId { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public Relationship? Relationship { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    [SensitiveData]
    public string? Address { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class SecondaryGuardianResponse
{
    public Guid Id { get; set; }
    public Guid ApplicationId { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public Relationship? Relationship { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    [SensitiveData]
    public string? Address { get; set; }
    public DateTime UpdatedAt { get; set; }
}
