using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>A key of the REST API as its owner sees it in the list. The key itself is shown once, when it is made (<see cref="CreateApiKeyResponse"/>).</summary>
public class ApiKeyResponse
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public ApiKeyAccess Access { get; set; }

    /// <summary>The key reads birth numbers, health data, sensitive answers, notes of the parents, addresses and files.</summary>
    public bool SensitiveData { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When the key stops working by itself; null = never.</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>The key has stopped working by itself (the time of the server).</summary>
    public bool IsExpired { get; set; }

    /// <summary>The last use, noted at most once in a few minutes; null = never used.</summary>
    public DateTime? LastUsedAt { get; set; }
}

public class CreateApiKeyRequest
{
    public const int NameMaxLength = 100;

    /// <summary>The longest validity in days (ten years); a key without an end is one without <see cref="ValidDays"/>.</summary>
    public const int MaxValidDays = 3650;

    /// <summary>What the key is for, so its owner recognizes it in the list.</summary>
    [Required(ErrorMessage = "Vyplňte název klíče.")]
    [StringLength(NameMaxLength, ErrorMessage = "Název klíče může mít nejvýše 100 znaků.")]
    public string Name { get; set; } = string.Empty;

    [EnumDataType(typeof(ApiKeyAccess), ErrorMessage = "Vyberte, co klíč smí.")]
    public ApiKeyAccess Access { get; set; }

    /// <summary>Whether the key reads birth numbers, health data, sensitive answers, notes of the parents, addresses and files.</summary>
    public bool SensitiveData { get; set; }

    /// <summary>For how many days the key works; null = until it is revoked.</summary>
    [Range(1, MaxValidDays, ErrorMessage = "Platnost klíče je 1 až 3650 dní.")]
    public int? ValidDays { get; set; }

    /// <summary>The password of the account, given again.</summary>
    [Required(ErrorMessage = "Vyplňte heslo k účtu.")]
    public string Password { get; set; } = string.Empty;
}

/// <summary>The answer to the making of a key: the only moment the key itself is told, the server keeps just its hash.</summary>
public class CreateApiKeyResponse
{
    public ApiKeyResponse Key { get; set; } = new();

    /// <summary>The key (<c>tbm_…</c>).</summary>
    public string Secret { get; set; } = string.Empty;
}
