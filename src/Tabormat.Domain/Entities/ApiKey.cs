using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// A key of the REST API: with it a program calls the API as the organizer who made it. Only the SHA-256 of the key is kept, the key is shown once. It says
/// whether it may write and whether it reads sensitive data. A new password does not end it (an automation would stop without anybody noticing); it ends when its owner revokes it,
/// when it expires, or when the account is deleted or is not an organizer any more.
/// </summary>
public class ApiKey
{
    public const int NameMaxLength = 100;

    /// <summary>The length of <see cref="KeyHash"/>: SHA-256 in hexadecimal.</summary>
    public const int HashLength = 64;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>What the key is for, as its owner named it.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>SHA-256 of the whole key, hexadecimal in lower case.</summary>
    public string KeyHash { get; set; } = string.Empty;

    public ApiKeyAccess Access { get; set; }

    /// <summary>The key reads sensitive data (birth numbers, health data, sensitive answers, notes of the parents, addresses, files).</summary>
    public bool SensitiveData { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Null = the key does not expire.</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>The last use (updated at most once in a few minutes); null = never.</summary>
    public DateTime? LastUsedAt { get; set; }

    public DateTime? RevokedAt { get; set; }
}
