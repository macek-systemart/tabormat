using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>What the API knows about the caller after a key is accepted (the claims of its principal).</summary>
public sealed record ApiKeyInfo(Guid KeyId, Guid UserId, string Email, ApiKeyAccess Access, bool SensitiveData);

/// <summary>The keys of the REST API: the check of a presented key on every request and what the organizer does with his keys (the list, a new one, the revocation).</summary>
public interface IApiKeyService
{
    /// <summary>
    /// The owner and the rights of a presented key; null when it does not work: unknown, revoked, expired, or its account is deleted or is not an organizer any more. The reason is
    /// not told, so a probe learns nothing.
    /// </summary>
    Task<ApiKeyInfo?> ValidateAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>The keys of the organizer that are not revoked (the expired ones too, so he sees why a program stopped), newest first.</summary>
    Task<(IReadOnlyList<ApiKeyResponse>? Keys, string? Error, int StatusCode)> ListAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>How many keys of the user work now (not revoked, not expired); 0 for a user who can have none.</summary>
    Task<int> CountWorkingAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes a key after the password of the account is confirmed (checked like a sign-in): a wrong one 400 and an entry of the audit, a locked check 429, too many keys 409. The new key goes to the audit
    /// and to the sign-in address. <paramref name="clientNetwork"/> is the network of the client (<c>ClientNetwork.PartitionKey</c>).
    /// </summary>
    Task<(CreateApiKeyResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid userId, CreateApiKeyRequest request, string clientNetwork, CancellationToken cancellationToken = default);

    /// <summary>Revokes a key of the organizer at once. The key of somebody else, a revoked one and a missing one all answer 404.</summary>
    Task<(string? Error, int StatusCode)> RevokeAsync(Guid userId, Guid keyId, string clientNetwork, CancellationToken cancellationToken = default);
}
