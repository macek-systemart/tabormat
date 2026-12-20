using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.ApiKeys;

/// <inheritdoc cref="IApiKeyService"/>
/// <remarks>Only an account with the profile of an organizer has keys; the administrator passes the policy of the controller and is refused here. The log names a key by its id, never by a part of it.</remarks>
public sealed class ApiKeyService(
    TabormatDbContext db, IOrganizerRepository organizers, IUserRepository users, IPasswordConfirmationService passwordConfirmation,
    IInstanceAuditService audit, IApiKeyNotificationService notifications, TimeProvider time, ILogger<ApiKeyService> logger) : IApiKeyService
{
    /// <summary>The use of a key is noted at most this often: a busy program does not write the row on every request.</summary>
    public static readonly TimeSpan LastUsedGranularity = TimeSpan.FromMinutes(5);

    /// <summary>The keys of one organizer that work at the same time.</summary>
    public const int MaxActiveKeys = 20;

    public const string NoOrganizerError = "Klíče API spravuje jen pořadatel.";
    public const string NameRequiredError = "Vyplňte název klíče.";
    public const string WrongPasswordError = "Heslo je nesprávné.";
    public const string NotFoundError = "Klíč nebyl nalezen.";
    public static readonly string TooManyError = $"Najednou může platit nejvýše {MaxActiveKeys} klíčů. Nejdřív některý odvolejte.";

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public async Task<ApiKeyInfo?> ValidateAsync(string key, CancellationToken cancellationToken = default)
    {
        // A value of another shape cannot be a key of ours: refused without a lookup.
        if (!OAuthTokens.IsApiKeyShape(key))
        {
            return null;
        }

        var hash = OAuthTokens.Hash(key);
        var row = await db.ApiKeys.AsNoTracking()
            .Where(k => k.KeyHash == hash)
            .Select(k => new { k.Id, k.UserId, k.Access, k.SensitiveData, k.ExpiresAt, k.LastUsedAt, k.RevokedAt, k.User.Email, k.User.Role, k.User.DeletedAt })
            .FirstOrDefaultAsync(cancellationToken);
        var now = UtcNow;
        if (row is null || row.RevokedAt is not null || row.ExpiresAt <= now)
        {
            return null;
        }

        if (row.DeletedAt is not null || row.Role != UserRole.Organizer || !await organizers.ExistsByUserIdAsync(row.UserId, cancellationToken))
        {
            // Revoked, not only refused: the role coming back must not bring the key back to life (a change that went around the save of the context ends here).
            await db.ApiKeys.Where(k => k.Id == row.Id && k.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(k => k.RevokedAt, now), cancellationToken);
            logger.LogWarning("API key {ApiKeyId} was revoked: its account is deleted or is not an organizer any more.", row.Id);
            return null;
        }

        if (row.LastUsedAt is null || now - row.LastUsedAt >= LastUsedGranularity)
        {
            var threshold = now - LastUsedGranularity;
            await db.ApiKeys.Where(k => k.Id == row.Id && (k.LastUsedAt == null || k.LastUsedAt <= threshold))
                .ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, now), cancellationToken);
        }

        return new ApiKeyInfo(row.Id, row.UserId, row.Email, row.Access, row.SensitiveData);
    }

    public async Task<(IReadOnlyList<ApiKeyResponse>? Keys, string? Error, int StatusCode)> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (!await organizers.ExistsByUserIdAsync(userId, cancellationToken))
        {
            return (null, NoOrganizerError, 403);
        }

        var keys = await db.ApiKeys.AsNoTracking()
            .Where(k => k.UserId == userId && k.RevokedAt == null)
            .OrderByDescending(k => k.CreatedAt)
            .ToListAsync(cancellationToken);
        return ([.. keys.Select(Map)], null, 200);
    }

    public Task<int> CountWorkingAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var now = UtcNow;
        return db.ApiKeys.CountAsync(k => k.UserId == userId && k.RevokedAt == null && (k.ExpiresAt == null || k.ExpiresAt > now), cancellationToken);
    }

    public async Task<(CreateApiKeyResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid userId, CreateApiKeyRequest request, string clientNetwork, CancellationToken cancellationToken = default)
    {
        if (!await organizers.ExistsByUserIdAsync(userId, cancellationToken)
            || await users.GetByIdAsync(userId, cancellationToken) is not { DeletedAt: null, Role: UserRole.Organizer } user)
        {
            return (null, NoOrganizerError, 403);
        }

        // The name goes into the list and into an e-mail: one line, without invisible and control characters.
        var name = string.Concat((request.Name ?? string.Empty).Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)).Trim();
        if (name.Length == 0)
        {
            return (null, NameRequiredError, 400);
        }

        switch (await passwordConfirmation.ConfirmAsync(user, request.Password, clientNetwork, cancellationToken))
        {
            case PasswordConfirmationResult.Locked:
                return (null, PasswordConfirmationService.LockedMessage, 429);
            case PasswordConfirmationResult.Wrong:
                await audit.RecordAsync(InstanceAuditActions.ApiKeyWrongPassword, userId, null, clientNetwork, cancellationToken);
                return (null, WrongPasswordError, 400);
        }

        if (await CountWorkingAsync(userId, cancellationToken) >= MaxActiveKeys)
        {
            return (null, TooManyError, 409);
        }

        var now = UtcNow;
        var secret = OAuthTokens.NewToken(OAuthTokens.ApiKeyPrefix);
        var key = new ApiKey
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name.Length <= ApiKey.NameMaxLength ? name : name[..ApiKey.NameMaxLength],
            KeyHash = OAuthTokens.Hash(secret),
            Access = request.Access,
            SensitiveData = request.SensitiveData,
            CreatedAt = now,
            ExpiresAt = request.ValidDays is { } days ? now.AddDays(days) : null,
        };
        db.ApiKeys.Add(key);
        await db.SaveChangesAsync(cancellationToken);

        var response = Map(key);
        logger.LogInformation("API key {ApiKeyId} ({Access}, sensitive data {SensitiveData}) was made by user {UserId}.", key.Id, key.Access, key.SensitiveData, userId);
        await audit.RecordAsync(InstanceAuditActions.ApiKeyCreated, userId, ApiKeyNotificationService.AccessText(response), clientNetwork, cancellationToken);
        try
        {
            await notifications.NotifyCreatedAsync(user.Email, response, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The key is made and in the audit; a queue that is down does not undo it.
            logger.LogWarning(ex, "The e-mail that API key {ApiKeyId} was made was not queued.", key.Id);
        }

        return (new CreateApiKeyResponse { Key = response, Secret = secret }, null, 201);
    }

    public async Task<(string? Error, int StatusCode)> RevokeAsync(Guid userId, Guid keyId, string clientNetwork, CancellationToken cancellationToken = default)
    {
        if (!await organizers.ExistsByUserIdAsync(userId, cancellationToken))
        {
            return (NoOrganizerError, 403);
        }

        var now = UtcNow;
        var revoked = await db.ApiKeys.Where(k => k.Id == keyId && k.UserId == userId && k.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(k => k.RevokedAt, now), cancellationToken);
        if (revoked == 0)
        {
            return (NotFoundError, 404);
        }

        logger.LogInformation("API key {ApiKeyId} was revoked by user {UserId}.", keyId, userId);
        await audit.RecordAsync(InstanceAuditActions.ApiKeyRevoked, userId, null, clientNetwork, cancellationToken);
        return (null, 204);
    }

    private ApiKeyResponse Map(ApiKey key) => new()
    {
        Id = key.Id,
        Name = key.Name,
        Access = key.Access,
        SensitiveData = key.SensitiveData,
        CreatedAt = key.CreatedAt,
        ExpiresAt = key.ExpiresAt,
        IsExpired = key.ExpiresAt <= UtcNow,
        LastUsedAt = key.LastUsedAt,
    };
}
