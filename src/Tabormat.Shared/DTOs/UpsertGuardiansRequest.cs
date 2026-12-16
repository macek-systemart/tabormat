using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class UpsertGuardiansRequest
{
    /// <summary>The first guardian; may be left out when the event does not require one.</summary>
    public PrimaryGuardianRequest? PrimaryGuardian { get; set; }

    public SecondaryGuardianRequest? SecondaryGuardian { get; set; }
}

public class PrimaryGuardianRequest
{
    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;

    public Relationship? Relationship { get; set; }

    public string Email { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;

    public string? Address { get; set; }
}

public class SecondaryGuardianRequest
{
    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public Relationship? Relationship { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Address { get; set; }
}
