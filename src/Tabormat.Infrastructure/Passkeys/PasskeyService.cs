using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Exceptions;
using Fido2NetLib.Objects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Passkeys;

/// <inheritdoc cref="IPasskeyService"/>
/// <remarks>
/// The relying party is the frontend: its host (<c>Frontend:BaseUrl</c>) is the RP ID and its origin the only origin an answer may come from. The options ask
/// for a discoverable credential (<c>residentKey: required</c>) with ES256 or RS256, user verification preferred and the attestation <c>none</c>; the user
/// handle is the 16 bytes of the id of the account. Fido2NetLib verifies the answers; <see cref="PasskeyKeyCheck"/> reads each answer before it, so a key of
/// another kind never reaches the library (and NSec with libsodium is never loaded).
/// </remarks>
public sealed class PasskeyService(
    TabormatDbContext db,
    IOptions<FrontendSettings> frontend,
    IBrandingService branding,
    IAuthService auth,
    TimeProvider time,
    ILogger<PasskeyService> logger) : IPasskeyService
{
    public const string OnlyParentText = "Přístupový klíč si může přidat jen rodič.";

    public const string ReauthText = "Pro přidání přístupového klíče se přihlaste znovu.";

    public const string RegistrationGoneText = "Přidání přístupového klíče vypršelo. Zkuste to prosím znovu.";

    public const string RegistrationFailedText = "Přístupový klíč se nepodařilo přidat. Zkuste to prosím znovu.";

    public const string AlreadyAddedText = "Tento přístupový klíč už je přidaný.";

    public const string NotFoundText = "Přístupový klíč nenalezen.";

    /// <summary>One sentence for every failed sign-in: an unknown key, a wrong signature or an expired request look the same.</summary>
    public const string SignInFailedText = "Přihlášení klíčem se nepodařilo.";

    /// <summary>The name of the relying party on an instance without a brand: the application, never the name of the software.</summary>
    public const string NeutralName = "Přihlášky";

    /// <summary>The algorithms the options ask for, in the order of preference: ES256, then RS256 (Windows Hello). Nothing else is accepted.</summary>
    public static readonly IReadOnlyList<PubKeyCredParam> Algorithms = [PubKeyCredParam.ES256, PubKeyCredParam.RS256];

    private const int UserHandleLength = 16;

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public async Task<(PasskeyOptionsResponse? Response, string? Error, int StatusCode)> StartRegistrationAsync(
        Guid userId, DateTime? authenticatedAt, CancellationToken cancellationToken = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        if (user is null)
        {
            return (null, "Uživatel není přihlášen.", 401);
        }

        if (user.Role != UserRole.Parent)
        {
            return (null, OnlyParentText, 403);
        }

        // A session left open (or stolen) must not give the account a way in of somebody else for good.
        if (!RecentSignIn.Is(authenticatedAt, UtcNow))
        {
            return (null, ReauthText, 403);
        }

        var existing = await db.PasskeyCredentials.AsNoTracking().Where(c => c.UserId == userId)
            .Select(c => new { c.CredentialId, c.Transports }).ToListAsync(cancellationToken);
        var brand = await branding.GetAsync(cancellationToken);
        var options = Fido2For(RelyingPartyName(brand)).RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User { Id = UserHandle(userId), Name = user.Email, DisplayName = user.Email },
            // The authenticator already holding a passkey of this account says so instead of making a second one.
            ExcludeCredentials = [.. existing.Select(c => new PublicKeyCredentialDescriptor(PublicKeyCredentialType.PublicKey, c.CredentialId, Transports(c.Transports)))],
            AuthenticatorSelection = new AuthenticatorSelection
            {
                ResidentKey = ResidentKeyRequirement.Required,
                UserVerification = UserVerificationRequirement.Preferred,
            },
            AttestationPreference = AttestationConveyancePreference.None,
            PubKeyCredParams = Algorithms,
        });

        var json = options.ToJson();
        var requestId = await SaveChallengeAsync(PasskeyChallengeKind.Register, user, json, cancellationToken);
        return (new PasskeyOptionsResponse { RequestId = requestId, OptionsJson = json }, null, 200);
    }

    public async Task<(PasskeyResponse? Response, string? Error, int StatusCode)> RegisterAsync(
        Guid userId, PasskeyRegisterRequest request, CancellationToken cancellationToken = default)
    {
        var challenge = await ConsumeAsync(request.RequestId, PasskeyChallengeKind.Register, userId, cancellationToken);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        // The registration was of the account as it was at its start: a reset or a change of the password since then ends it.
        if (challenge is null || user is null || user.Role != UserRole.Parent || user.SecurityStamp != challenge.UserSecurityStamp)
        {
            return (null, RegistrationGoneText, 400);
        }

        var raw = Read<AuthenticatorAttestationRawResponse>(request.AttestationJson);
        if (raw?.Response is null)
        {
            return (null, RegistrationFailedText, 400);
        }

        if (PasskeyKeyCheck.RefuseAttestation(raw.Response.AttestationObject) is { } reason)
        {
            logger.LogWarning("A passkey of user {UserId} was refused before its verification: {Reason}.", userId, reason);
            return (null, RegistrationFailedText, 400);
        }

        RegisteredPublicKeyCredential credential;
        try
        {
            credential = await Fido2For(string.Empty).MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = raw,
                OriginalOptions = CredentialCreateOptions.FromJson(challenge.OptionsJson),
                // A credential signs in to one account of the instance, whoever's it is.
                IsCredentialIdUniqueToUserCallback = async (args, ct) => !await db.PasskeyCredentials.AnyAsync(c => c.CredentialId == args.CredentialId, ct),
            }, cancellationToken);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            var code = (ex as Fido2VerificationException)?.Code;
            logger.LogInformation("A passkey of user {UserId} was not added: {Code}.", userId, code?.ToString() ?? ex.GetType().Name);
            return code == Fido2ErrorCode.NonUniqueCredentialId ? (null, AlreadyAddedText, 409) : (null, RegistrationFailedText, 400);
        }

        var count = await db.PasskeyCredentials.CountAsync(c => c.UserId == userId, cancellationToken);
        var passkey = new PasskeyCredential
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CredentialId = credential.Id,
            PublicKey = credential.PublicKey,
            SignCount = credential.SignCount,
            // The request allows 100 characters (PasskeyRegisterRequest), the trimmed name fits the column.
            Name = string.IsNullOrWhiteSpace(request.Name) ? $"Přístupový klíč {count + 1}" : request.Name.Trim(),
            Transports = credential.Transports is { Length: > 0 } transports ? [.. transports.Select(TransportName)] : null,
            IsBackupEligible = credential.IsBackupEligible,
            IsBackedUp = credential.IsBackedUp,
            AaGuid = credential.AaGuid == Guid.Empty ? null : credential.AaGuid,
            CreatedAt = UtcNow,
        };
        db.PasskeyCredentials.Add(passkey);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two registrations of one answer at once: the other one added it.
            db.ChangeTracker.Clear();
            return (null, AlreadyAddedText, 409);
        }

        logger.LogInformation("User {UserId} added a passkey.", userId);
        return (ToResponse(passkey), null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteAsync(Guid userId, Guid passkeyId, CancellationToken cancellationToken = default)
    {
        var removed = await db.PasskeyCredentials.Where(c => c.Id == passkeyId && c.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        if (removed == 0)
        {
            return (NotFoundText, 404);
        }

        logger.LogInformation("User {UserId} deleted a passkey.", userId);
        return (null, 204);
    }

    public async Task<List<PasskeyResponse>> ListAsync(Guid userId, CancellationToken cancellationToken = default) =>
        (await db.PasskeyCredentials.AsNoTracking().Where(c => c.UserId == userId).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(cancellationToken))
        .Select(ToResponse).ToList();

    public async Task<PasskeyOptionsResponse> StartSignInAsync(CancellationToken cancellationToken = default)
    {
        // No list of credentials: the authenticator offers the passkeys it holds for the instance and the person picks one.
        var options = Fido2For(string.Empty).GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = [],
            UserVerification = UserVerificationRequirement.Preferred,
        });
        var json = options.ToJson();
        var requestId = await SaveChallengeAsync(PasskeyChallengeKind.Assert, user: null, json, cancellationToken);
        return new PasskeyOptionsResponse { RequestId = requestId, OptionsJson = json };
    }

    public async Task<(LoginResponse? Response, string? Error, int StatusCode)> CompleteSignInAsync(PasskeySignInRequest request, CancellationToken cancellationToken = default)
    {
        var challenge = await ConsumeAsync(request.RequestId, PasskeyChallengeKind.Assert, userId: null, cancellationToken);
        var raw = challenge is null ? null : Read<AuthenticatorAssertionRawResponse>(request.AssertionJson);
        if (challenge is null || raw?.Response is null || raw.RawId is not { Length: > 0 })
        {
            return (null, SignInFailedText, 400);
        }

        if (PasskeyKeyCheck.RefuseAssertion(raw.Response.AuthenticatorData) is { } reason)
        {
            logger.LogWarning("A sign-in with a passkey was refused before its verification: {Reason}.", reason);
            return (null, SignInFailedText, 400);
        }

        // A discoverable credential always names its account: without the handle (or with another one) the answer is not of this instance's passkey.
        var credential = await db.PasskeyCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.CredentialId == raw.RawId, cancellationToken);
        if (credential is null || raw.Response.UserHandle is not { Length: UserHandleLength } handle || new Guid(handle) != credential.UserId)
        {
            return (null, SignInFailedText, 400);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == credential.UserId && u.DeletedAt == null, cancellationToken);
        if (user is null || user.Role != UserRole.Parent || user.EmailVerifiedAt is null)
        {
            return (null, SignInFailedText, 400);
        }

        VerifyAssertionResult verified;
        try
        {
            verified = await Fido2For(string.Empty).MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = raw,
                OriginalOptions = AssertionOptions.FromJson(challenge.OptionsJson),
                StoredPublicKey = credential.PublicKey,
                StoredSignatureCounter = (uint)credential.SignCount,
                IsUserHandleOwnerOfCredentialIdCallback = (args, _) => Task.FromResult(
                    args.UserHandle.Length == UserHandleLength && new Guid(args.UserHandle) == credential.UserId
                    && args.CredentialId.AsSpan().SequenceEqual(credential.CredentialId)),
            }, cancellationToken);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            logger.LogInformation("A sign-in with a passkey of user {UserId} failed: {Code}.", credential.UserId,
                (ex as Fido2VerificationException)?.Code.ToString() ?? ex.GetType().Name);
            return (null, SignInFailedText, 400);
        }

        // The counter only goes up: of two sign-ins at the same time with one counting authenticator, the one with the lower counter fails (a clone looks
        // the same). An authenticator that does not count (0, most synced passkeys) only gets the time.
        var now = UtcNow;
        var newCount = (long)verified.SignCount;
        var updated = await db.PasskeyCredentials
            .Where(c => c.Id == credential.Id && (newCount == 0 ? c.SignCount == 0 : c.SignCount < newCount))
            .ExecuteUpdateAsync(set => set
                .SetProperty(c => c.SignCount, newCount)
                .SetProperty(c => c.IsBackedUp, verified.IsBackedUp)
                .SetProperty(c => c.LastUsedAt, now), cancellationToken);
        if (updated == 0)
        {
            logger.LogWarning("A sign-in with a passkey of user {UserId} lost the race of its signature counter.", credential.UserId);
            return (null, SignInFailedText, 400);
        }

        var session = await auth.StartSessionAsync(user, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("User {UserId} signed in with a passkey.", user.Id);
        return (session, null, 200);
    }

    /// <summary>The user handle of an account: the 16 bytes of its id (no personal data); <c>new Guid(bytes)</c> reads it back.</summary>
    public static byte[] UserHandle(Guid userId) => userId.ToByteArray();

    /// <summary>
    /// The relying party of the instance: the host of the frontend as the RP ID and its origin as the only one, both in ASCII (an international domain in
    /// Punycode), the form browsers hash and send.
    /// </summary>
    public static (string Id, string Origin) RelyingParty(string frontendBaseUrl)
    {
        var baseUrl = new Uri(frontendBaseUrl);
        var host = baseUrl.IdnHost;
        return (host, baseUrl.IsDefaultPort ? $"{baseUrl.Scheme}://{host}" : $"{baseUrl.Scheme}://{host}:{baseUrl.Port}");
    }

    /// <summary>The name the authenticator shows next to the passkey: the brand of the instance, never the name of the software.</summary>
    public static string RelyingPartyName(BrandInfo brand) => brand.ShortName ?? brand.Name ?? NeutralName;

    private IFido2 Fido2For(string relyingPartyName)
    {
        var (id, origin) = RelyingParty(frontend.Value.BaseUrl);
        return new Fido2(new Fido2Configuration
        {
            RPID = id,
            RPName = relyingPartyName,
            Origins = new HashSet<string> { origin },
            Timeout = (uint)PasskeyChallenge.Lifetime.TotalMilliseconds,
        });
    }

    private async Task<string> SaveChallengeAsync(PasskeyChallengeKind kind, User? user, string optionsJson, CancellationToken cancellationToken)
    {
        var requestId = OAuthTokens.NewRequestId();
        var now = UtcNow;
        db.PasskeyChallenges.Add(new PasskeyChallenge
        {
            Id = Guid.NewGuid(),
            IdHash = OAuthTokens.Hash(requestId),
            Kind = kind,
            UserId = user?.Id,
            UserSecurityStamp = user?.SecurityStamp,
            OptionsJson = optionsJson,
            CreatedAt = now,
            ExpiresAt = now + PasskeyChallenge.Lifetime,
        });
        await db.SaveChangesAsync(cancellationToken);
        return requestId;
    }

    /// <summary>Spends the request once (one conditional update): of its kind, of this user (a registration), fresh. Null for anything else, all alike.</summary>
    private async Task<PasskeyChallenge?> ConsumeAsync(string? requestId, PasskeyChallengeKind kind, Guid? userId, CancellationToken cancellationToken)
    {
        if (!OAuthTokens.IsValidChallenge(requestId))
        {
            return null;
        }

        var now = UtcNow;
        var hash = OAuthTokens.Hash(requestId!);
        var spent = await db.PasskeyChallenges
            .Where(c => c.IdHash == hash && c.Kind == kind && c.UserId == userId && c.ConsumedAt == null && c.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.ConsumedAt, now), cancellationToken);
        return spent == 1 ? await db.PasskeyChallenges.AsNoTracking().SingleAsync(c => c.IdHash == hash, cancellationToken) : null;
    }

    /// <summary>
    /// The library refuses an answer with <see cref="Fido2VerificationException"/>; malformed input that slips past its own checks (a converter, a parser, a
    /// key that does not import) is a refused answer as well, never a 500.
    /// </summary>
    private static bool IsRefusal(Exception ex) =>
        ex is Fido2VerificationException or ArgumentException or FormatException or InvalidCastException or KeyNotFoundException or IndexOutOfRangeException
            or OverflowException or JsonException or System.Security.Cryptography.CryptographicException or System.Formats.Cbor.CborContentException;

    /// <summary>The JSON of the browser; null for anything that does not read (an unknown transport too).</summary>
    private static T? Read<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    private static PasskeyResponse ToResponse(PasskeyCredential passkey) => new()
    {
        Id = passkey.Id,
        Name = passkey.Name,
        CreatedAt = passkey.CreatedAt,
        LastUsedAt = passkey.LastUsedAt,
    };

    private static readonly Dictionary<AuthenticatorTransport, string> TransportNames = new()
    {
        [AuthenticatorTransport.Usb] = "usb",
        [AuthenticatorTransport.Nfc] = "nfc",
        [AuthenticatorTransport.Ble] = "ble",
        [AuthenticatorTransport.SmartCard] = "smart-card",
        [AuthenticatorTransport.Hybrid] = "hybrid",
        [AuthenticatorTransport.Internal] = "internal",
    };

    private static string TransportName(AuthenticatorTransport transport) => TransportNames[transport];

    private static AuthenticatorTransport[]? Transports(string[]? names) =>
        names is null ? null : [.. names.Select(name => TransportNames.FirstOrDefault(t => t.Value == name)).Where(t => t.Value is not null).Select(t => t.Key)];
}
