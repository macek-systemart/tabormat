using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>Private defaults for new applications. Never a source of identity or a live link from a guardian.</summary>
public sealed class ParentProfile
{
    public Guid UserId { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public Relationship? Relationship { get; set; }
    public bool PrefillGuardian { get; set; }

    /// <summary>Only a confirmed address. Pending addresses are bound into the verification code hash, not stored here.</summary>
    public string? ContactEmail { get; set; }
    public bool CopyToAccount { get; set; }
}
