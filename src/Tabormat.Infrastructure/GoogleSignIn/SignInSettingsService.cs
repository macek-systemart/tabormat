using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;

namespace Tabormat.Infrastructure.GoogleSignIn;

/// <inheritdoc cref="ISignInSettingsService"/>
public sealed class SignInSettingsService(
    TabormatDbContext db,
    IOrganizerRepository organizers,
    ISecretProtector secrets,
    IDemoMode demo,
    IInstanceAuditService audit,
    GoogleSignInUrls urls,
    TimeProvider time,
    ILogger<SignInSettingsService> logger) : ISignInSettingsService
{
    public const string NoOrganizerText = "Přihlášení rodičů nastavuje jen pořadatel.";

    public const string SecretsMissingText = "Přihlášení přes Google teď na této instalaci nejde nastavit (chybí klíč k ukládání tajných údajů).";

    public const string ClientIdRequiredText = "Vyplňte Client ID.";

    public const string ClientIdShapeText = "Client ID od Googlu končí na .apps.googleusercontent.com. Zkopírujte ho z Google Cloud Console.";

    public const string ClientSecretRequiredText = "Vyplňte Client secret.";

    public const string ClientSecretUnreadableText = "Uložený Client secret nejde přečíst, protože se změnil klíč instance. Zadejte Client secret znovu; když ho už nemáte, vytvořte v Google Cloud Console u klienta nový.";

    public const string ClientSecretTooLongText = "Client secret je příliš dlouhý. Zkopírujte ho z Google Cloud Console.";

    public const string GoogleClientIdSuffix = ".apps.googleusercontent.com";

    /// <summary>The longest client secret that is stored (Google's have about 35 characters).</summary>
    public const int ClientSecretMaxLength = 200;

    public async Task<(SignInSettingsResponse? Response, string? Error, int StatusCode)> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (!await organizers.ExistsByUserIdAsync(userId, cancellationToken))
        {
            return (null, NoOrganizerText, 403);
        }

        return (Response(await StoredAsync(cancellationToken)), null, 200);
    }

    public async Task<(SignInSettingsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid userId, UpdateSignInSettingsRequest request, string clientNetwork, CancellationToken cancellationToken = default)
    {
        if (!await organizers.ExistsByUserIdAsync(userId, cancellationToken))
        {
            return (null, NoOrganizerText, 403);
        }

        if (!secrets.IsConfigured)
        {
            return (null, SecretsMissingText, 409);
        }

        var clientId = request.GoogleClientId?.Trim();
        if (string.IsNullOrEmpty(clientId))
        {
            return (null, ClientIdRequiredText, 400);
        }

        // Google's client IDs are "<project number>-<random>.apps.googleusercontent.com": a value that is not one is a field copied wrong (the secret, the
        // project ID), and would only show up as an error at Google the first time a parent tries.
        if (clientId.Length > InstanceSignInSettings.ClientIdMaxLength || clientId.Length <= GoogleClientIdSuffix.Length
            || !clientId.EndsWith(GoogleClientIdSuffix, StringComparison.OrdinalIgnoreCase) || clientId.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return (null, ClientIdShapeText, 400);
        }

        var secret = request.GoogleClientSecret?.Trim();
        if (secret is { Length: > ClientSecretMaxLength })
        {
            return (null, ClientSecretTooLongText, 400);
        }

        var stored = await db.InstanceSignInSettings.FirstOrDefaultAsync(s => s.Id == InstanceSignInSettings.SingleId, cancellationToken);
        if (string.IsNullOrEmpty(secret))
        {
            if (stored?.GoogleClientSecretCipher is null)
            {
                return (null, ClientSecretRequiredText, 400);
            }

            // Keeping a secret the key of the instance cannot read would only answer "saved" while the sign-in stays off.
            if (!SecretIsReadable(stored))
            {
                return (null, ClientSecretUnreadableText, 400);
            }
        }

        if (stored is null)
        {
            stored = new InstanceSignInSettings();
            db.InstanceSignInSettings.Add(stored);
        }

        var wasOn = IsOn(stored);
        var clientIdChanged = !string.Equals(stored.GoogleClientId, clientId, StringComparison.Ordinal);
        stored.GoogleClientId = clientId;
        if (!string.IsNullOrEmpty(secret))
        {
            stored.GoogleClientSecretCipher = secrets.Encrypt(secret);
        }

        stored.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);

        // What changed, never the values: the client ID is not a secret, but the audit needs no more than that it changed.
        var detail = string.Join(", ", new[] { wasOn ? null : "zapnuto", clientIdChanged && wasOn ? "nové Client ID" : null, string.IsNullOrEmpty(secret) ? null : "nový Client secret" }
            .Where(part => part is not null));
        await audit.RecordAsync(InstanceAuditActions.GoogleSignInSaved, userId, detail.Length > 0 ? detail : null, clientNetwork, cancellationToken);
        logger.LogInformation("The sign-in of parents with Google was saved by user {UserId} (was on: {WasOn}, new secret: {NewSecret}).", userId, wasOn, !string.IsNullOrEmpty(secret));
        return (Response(stored), null, 200);
    }

    public async Task<(SignInSettingsResponse? Response, string? Error, int StatusCode)> TurnOffAsync(
        Guid userId, string clientNetwork, CancellationToken cancellationToken = default)
    {
        if (!await organizers.ExistsByUserIdAsync(userId, cancellationToken))
        {
            return (null, NoOrganizerText, 403);
        }

        var now = time.GetUtcNow().UtcDateTime;
        var cleared = await db.InstanceSignInSettings
            .Where(s => s.Id == InstanceSignInSettings.SingleId && (s.GoogleClientId != null || s.GoogleClientSecretCipher != null))
            .ExecuteUpdateAsync(set => set
                .SetProperty(s => s.GoogleClientId, (string?)null)
                .SetProperty(s => s.GoogleClientSecretCipher, (string?)null)
                .SetProperty(s => s.UpdatedAt, now), cancellationToken);
        if (cleared > 0)
        {
            await audit.RecordAsync(InstanceAuditActions.GoogleSignInOff, userId, null, clientNetwork, cancellationToken);
            logger.LogInformation("The sign-in of parents with Google was turned off by user {UserId}.", userId);
        }

        return (Response(await StoredAsync(cancellationToken)), null, 200);
    }

    public async Task<bool> IsGoogleOnAsync(CancellationToken cancellationToken = default) =>
        IsOn(await StoredAsync(cancellationToken));

    /// <summary>
    /// The client of the instance with the secret in plain text, for the exchange of a code; null while the sign-in with Google is off. A secret the key of the
    /// instance cannot read any more (a key that is gone) turns it off too, and the log says so without the secret.
    /// </summary>
    public async Task<GoogleClient?> GetGoogleClientAsync(CancellationToken cancellationToken = default)
    {
        var stored = await StoredAsync(cancellationToken);
        if (demo.IsEnabled || !secrets.IsConfigured || !IsComplete(stored))
        {
            return null;
        }

        try
        {
            return new GoogleClient(stored!.GoogleClientId!, secrets.Decrypt(stored.GoogleClientSecretCipher!));
        }
        catch (SecretProtectionException ex)
        {
            logger.LogWarning(ex, "The client secret of the sign-in with Google cannot be read with the key of the instance; the sign-in with Google is off until it is entered again.");
            return null;
        }
    }

    private Task<InstanceSignInSettings?> StoredAsync(CancellationToken cancellationToken) =>
        db.InstanceSignInSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == InstanceSignInSettings.SingleId, cancellationToken);

    private static bool IsComplete(InstanceSignInSettings? stored) =>
        !string.IsNullOrEmpty(stored?.GoogleClientId) && !string.IsNullOrEmpty(stored.GoogleClientSecretCipher);

    /// <summary>Both values are saved, the key of the instance is there and it reads the secret: what <see cref="GetGoogleClientAsync"/> hands out a client for.</summary>
    private bool IsOn(InstanceSignInSettings? stored) =>
        !demo.IsEnabled && secrets.IsConfigured && IsComplete(stored) && SecretIsReadable(stored!);

    /// <summary>Whether the key of the instance reads the stored secret; without a log line, the answer is asked for by every anonymous read of the features.</summary>
    private bool SecretIsReadable(InstanceSignInSettings stored)
    {
        try
        {
            secrets.Decrypt(stored.GoogleClientSecretCipher!);
            return true;
        }
        catch (SecretProtectionException)
        {
            return false;
        }
    }

    private SignInSettingsResponse Response(InstanceSignInSettings? stored)
    {
        var complete = !demo.IsEnabled && secrets.IsConfigured && IsComplete(stored);
        var readable = complete && SecretIsReadable(stored!);
        return new()
        {
            GoogleClientId = stored?.GoogleClientId,
            HasGoogleClientSecret = !string.IsNullOrEmpty(stored?.GoogleClientSecretCipher),
            GoogleRedirectUri = urls.Callback,
            SecretsConfigured = secrets.IsConfigured,
            GoogleEnabled = readable,
            GoogleSecretUnreadable = complete && !readable,
        };
    }
}

/// <summary>The OAuth client of the organization's Google project, the secret in plain text: kept in memory only for the exchange of one code.</summary>
public sealed record GoogleClient(string ClientId, string ClientSecret)
{
    // The secret never reaches a log line through a record printed whole.
    public override string ToString() => $"GoogleClient {{ ClientId = {ClientId} }}";
}
