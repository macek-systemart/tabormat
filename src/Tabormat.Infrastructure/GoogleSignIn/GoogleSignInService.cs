using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.GoogleSignIn;

/// <inheritdoc cref="IGoogleSignInService"/>
/// <remarks>
/// Who the person is decides the account, in this order: the Google account linked already (its <c>sub</c>), then the e-mail. A new e-mail gets a new parent
/// account, an unverified one is taken over like a new registration takes it over (its password, its codes and its sessions go), and a verified parent is
/// linked only when Google is the authority of the address (<c>@gmail.com</c> or a Google Workspace domain, the claim <c>hd</c>): any other address can be
/// added to a Google account without proving it to Google, so its owner signs in with the password and links Google there. Accounts of organizers are refused.
/// </remarks>
public sealed class GoogleSignInService(
    TabormatDbContext db,
    SignInSettingsService signInSettings,
    GoogleTokenClient tokens,
    GoogleSignInUrls urls,
    IOptions<GoogleSignInSettings> settings,
    IOptions<InstanceSettings> instance,
    IAuthService auth,
    IOrganizerRepository organizers,
    IPasswordHasher passwords,
    IEmailVerificationService verification,
    TimeProvider time,
    ILogger<GoogleSignInService> logger) : IGoogleSignInService, IGoogleSignInCallback
{
    public const string DisabledText = "Přihlášení přes Google je na této instanci vypnuté.";

    public const string TicketGoneText = "Přihlášení přes Google vypršelo nebo už bylo dokončené. Zkuste to prosím znovu.";

    public const string ReauthText = "Pro propojení s Googlem se přihlaste znovu.";

    public const string AlreadyLinkedText = "Účet už je propojený s účtem Google.";

    public const string NoPasswordText = "Účet nemá heslo, bez Googlu byste se do něj nepřihlásili. Nejdřív si nastavte heslo.";

    public const string OnlyParentText = GoogleSignInErrors.OrganizerAccountText;

    /// <summary>What a parent shares with the instance: who he is (<c>sub</c>) and his e-mail. No name, no photo.</summary>
    public const string Scope = "openid email";

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public async Task<(GoogleSignInStartResponse? Response, string? Error, int StatusCode)> StartAsync(string? returnUrl, CancellationToken cancellationToken = default)
    {
        var client = await signInSettings.GetGoogleClientAsync(cancellationToken);
        return client is null ? (null, DisabledText, 409) : await BeginAsync(client, LocalPath(returnUrl), linkUser: null, cancellationToken);
    }

    public async Task<(GoogleSignInStartResponse? Response, string? Error, int StatusCode)> StartLinkAsync(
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

        // Off before anything else: nobody signs in again for a feature that is not there.
        var client = await signInSettings.GetGoogleClientAsync(cancellationToken);
        if (client is null)
        {
            return (null, DisabledText, 409);
        }

        if (await db.ExternalLogins.AnyAsync(l => l.UserId == userId && l.Provider == ExternalLogin.Google, cancellationToken))
        {
            return (null, AlreadyLinkedText, 409);
        }

        // A session left open (or stolen) must not tie a Google account of somebody else to the account for good.
        if (!RecentSignIn.Is(authenticatedAt, UtcNow))
        {
            return (null, ReauthText, 403);
        }

        return await BeginAsync(client, returnUrl: null, user, cancellationToken);
    }

    private async Task<(GoogleSignInStartResponse? Response, string? Error, int StatusCode)> BeginAsync(
        GoogleClient client, string? returnUrl, User? linkUser, CancellationToken cancellationToken)
    {
        var state = OAuthTokens.NewRequestId();
        var binding = OAuthTokens.NewRequestId();
        var verifier = OAuthTokens.NewRequestId();
        var nonce = OAuthTokens.NewRequestId();
        var now = UtcNow;
        db.ExternalSignInRequests.Add(new ExternalSignInRequest
        {
            Id = Guid.NewGuid(),
            StateHash = OAuthTokens.Hash(state),
            BindingHash = OAuthTokens.Hash(binding),
            CodeVerifier = verifier,
            Nonce = nonce,
            ReturnUrl = returnUrl,
            LinkUserId = linkUser?.Id,
            // A linking belongs to the account as it is now: a reset or a change of the password before it ends makes it worthless.
            UserSecurityStamp = linkUser?.SecurityStamp,
            CreatedAt = now,
            ExpiresAt = now + ExternalSignInRequest.Lifetime,
        });
        await db.SaveChangesAsync(cancellationToken);

        var authorizationUrl = QueryHelpers.AddQueryString(settings.Value.AuthorizationEndpointOrGoogle, new Dictionary<string, string?>
        {
            ["client_id"] = client.ClientId,
            ["redirect_uri"] = urls.Callback,
            ["response_type"] = "code",
            ["scope"] = Scope,
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = OAuthTokens.S256(verifier),
            ["code_challenge_method"] = "S256",
            // The person picks the account every time: a shared computer signed in to somebody's Google must not sign him in unasked.
            ["prompt"] = "select_account",
        });
        return (new GoogleSignInStartResponse { AuthorizationUrl = authorizationUrl, Binding = binding }, null, 200);
    }

    /// <summary>
    /// The return of the browser from Google: the address of the page of the SPA to send it to, with the ticket or the code of the reason in the fragment.
    /// The state is spent on the first call (a repeated or forged one is <c>expired</c>), the verifier and the nonce go with it.
    /// </summary>
    public async Task<string> CallbackAsync(string? state, string? code, string? error, CancellationToken cancellationToken = default)
    {
        if (!OAuthTokens.IsValidChallenge(state))
        {
            return urls.LoginError(GoogleSignInErrors.Expired, null);
        }

        var now = UtcNow;
        var stateHash = OAuthTokens.Hash(state!);
        var spent = await db.ExternalSignInRequests
            .Where(r => r.StateHash == stateHash && r.CallbackAt == null && r.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.CallbackAt, now), cancellationToken);
        var request = spent == 1 ? await db.ExternalSignInRequests.AsNoTracking().FirstOrDefaultAsync(r => r.StateHash == stateHash, cancellationToken) : null;
        if (request is null || request.CodeVerifier is null || request.Nonce is null)
        {
            return urls.LoginError(GoogleSignInErrors.Expired, null);
        }

        var outcome = await DecideAsync(request, code, error, now, cancellationToken);
        logger.LogInformation("A sign-in with Google ended: {Outcome} (linking: {Linking}, user {UserId}).",
            outcome.Error ?? "ticket", request.LinkUserId is not null, outcome.UserId);
        return outcome.Error is null ? urls.TicketPage(outcome.Ticket!)
            : request.LinkUserId is not null ? urls.AccountError(outcome.Error)
            : urls.LoginError(outcome.Error, request.ReturnUrl);
    }

    private sealed record Outcome(string? Error, string? Ticket = null, Guid? UserId = null);

    private async Task<Outcome> DecideAsync(ExternalSignInRequest request, string? code, string? error, DateTime now, CancellationToken cancellationToken)
    {
        // Google's own refusal (the person cancelled, or the client is wrong): nothing to exchange.
        if (!string.IsNullOrEmpty(error))
        {
            return await FailAsync(request, error == "access_denied" ? GoogleSignInErrors.Cancelled : GoogleSignInErrors.Failed, cancellationToken);
        }

        var client = await signInSettings.GetGoogleClientAsync(cancellationToken);
        if (client is null)
        {
            return await FailAsync(request, GoogleSignInErrors.Disabled, cancellationToken);
        }

        if (string.IsNullOrEmpty(code) || code.Length > 2048)
        {
            return await FailAsync(request, GoogleSignInErrors.Failed, cancellationToken);
        }

        var identity = await tokens.ExchangeAsync(client, code, request.CodeVerifier!, urls.Callback, request.Nonce!, cancellationToken);
        if (identity is null)
        {
            return await FailAsync(request, GoogleSignInErrors.Failed, cancellationToken);
        }

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var (failure, userId) = request.LinkUserId is { } linkUserId
                ? await CheckLinkAsync(linkUserId, request.UserSecurityStamp, identity, cancellationToken)
                : await ResolveAccountAsync(request, identity, now, cancellationToken);
            if (failure is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return await FailAsync(request, failure, cancellationToken);
            }

            var ticket = OAuthTokens.NewRequestId();
            await db.SaveChangesAsync(cancellationToken);
            // A change to the account between the callback and redemption must invalidate the ticket.
            var stamp = request.LinkUserId is null && userId is not null
                ? await db.Users.Where(u => u.Id == userId).Select(u => (Guid?)u.SecurityStamp).SingleAsync(cancellationToken)
                : request.UserSecurityStamp;
            await db.ExternalSignInRequests.Where(r => r.Id == request.Id).ExecuteUpdateAsync(set => set
                .SetProperty(r => r.CodeVerifier, (string?)null)
                .SetProperty(r => r.Nonce, (string?)null)
                .SetProperty(r => r.ResultUserId, userId)
                .SetProperty(r => r.PendingRegistrationEmail, request.PendingRegistrationEmail)
                .SetProperty(r => r.ResultSubject, identity.Subject)
                .SetProperty(r => r.UserSecurityStamp, stamp)
                .SetProperty(r => r.TicketHash, OAuthTokens.Hash(ticket))
                .SetProperty(r => r.TicketExpiresAt, now + ExternalSignInRequest.TicketLifetime), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, ticket, userId);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two sign-ins of one new person at the same time: the other one made the account or the link, this one tries again.
            db.ChangeTracker.Clear();
            return await FailAsync(request, GoogleSignInErrors.Failed, cancellationToken);
        }
    }

    /// <summary>The account of a sign-in (see the remarks of the class); the change is in the context, saved by the caller in its transaction.</summary>
    private async Task<(string? Failure, Guid? UserId)> ResolveAccountAsync(ExternalSignInRequest request, GoogleIdentity identity, DateTime now, CancellationToken cancellationToken)
    {
        var linked = await db.ExternalLogins.Include(l => l.User)
            .FirstOrDefaultAsync(l => l.Provider == ExternalLogin.Google && l.Subject == identity.Subject, cancellationToken);
        if (linked is not null)
        {
            // The erasure of an account deletes its links, so a deleted one is not expected here; it signs nobody in all the same.
            if (linked.User.DeletedAt is not null)
            {
                return (GoogleSignInErrors.Failed, null);
            }

            if (linked.User.Role != UserRole.Parent)
            {
                return (GoogleSignInErrors.OrganizerAccount, null);
            }

            linked.LastUsedAt = now;
            return (null, linked.UserId);
        }

        if (!identity.EmailVerified)
        {
            return (GoogleSignInErrors.EmailNotVerified, null);
        }

        var email = AccountEmail.Normalize(identity.Email);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (user?.DeletedAt is not null)
            return (GoogleSignInErrors.Failed, null);

        if (user is null || user.EmailVerifiedAt is null && user.Role is UserRole.Parent or UserRole.Organizer)
        {
            if (!instance.Value.AllowMultipleOrganizers && !await db.Organizers.AnyAsync(cancellationToken))
                return (GoogleSignInErrors.NotSetUp, null);
            if (user is not null && await OwnsDataAsync(user.Id, cancellationToken))
                return (GoogleSignInErrors.LinkRequired, null);

            // The notice may be enabled or changed before the original tab redeems the ticket.
            request.PendingRegistrationEmail = email;
            return (null, user?.Id);
        }

        if (user.Role != UserRole.Parent)
        {
            return (GoogleSignInErrors.OrganizerAccount, null);
        }

        if (!IsAuthoritative(identity))
        {
            return (GoogleSignInErrors.LinkRequired, null);
        }

        if (await db.ExternalLogins.AnyAsync(l => l.UserId == user.Id && l.Provider == ExternalLogin.Google, cancellationToken))
        {
            return (GoogleSignInErrors.OtherGoogleAccount, null);
        }

        Link(user.Id, identity.Subject, now);
        return (null, user.Id);
    }

    private async Task<User> RegisterParentAsync(User? user, string email, string subject, OrganizerPrivacyPolicy? policy,
        DateTime now, CancellationToken cancellationToken)
    {
        if (user is null)
        {
            user = new User { Id = Guid.NewGuid(), Email = email };
            db.Users.Add(user);
        }
        else
        {
            await verification.RevokeCodesAsync(user, cancellationToken);
            await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.RevokedAt, now), cancellationToken);
            var profile = await db.Organizers.FirstOrDefaultAsync(o => o.UserId == user.Id, cancellationToken);
            if (profile is not null)
                db.Organizers.Remove(profile);
        }
        WithoutPassword(user, now);
        user.Role = UserRole.Parent;
        user.CreatedAt = now;
        user.EmailVerifiedAt = now;
        RegistrationNotice.Record(user, policy, now);
        Link(user.Id, subject, now);
        return user;
    }

    /// <summary>
    /// A linking ends in the ticket only: the Google account is linked when the signed-in user redeems it with the binding of his tab
    /// (<see cref="CompleteLinkAsync"/>). The callback alone links nothing, so an address of a linking that ends in the browser of somebody else signed in to
    /// his own Google ties nothing to the account that started it.
    /// </summary>
    private async Task<(string? Failure, Guid? UserId)> CheckLinkAsync(Guid userId, Guid? stamp, GoogleIdentity identity, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        if (user is null || user.Role != UserRole.Parent)
        {
            return (GoogleSignInErrors.OrganizerAccount, null);
        }

        // The password was reset or changed since the start: the linking was of the account as it was then.
        if (user.SecurityStamp != stamp)
        {
            return (GoogleSignInErrors.Expired, null);
        }

        var owner = await db.ExternalLogins.Where(l => l.Provider == ExternalLogin.Google && l.Subject == identity.Subject)
            .Select(l => (Guid?)l.UserId).FirstOrDefaultAsync(cancellationToken);
        return owner is { } other && other != userId ? (GoogleSignInErrors.LinkedElsewhere, null) : (null, userId);
    }

    private async Task<Outcome> FailAsync(ExternalSignInRequest request, string error, CancellationToken cancellationToken)
    {
        await db.ExternalSignInRequests.Where(r => r.Id == request.Id).ExecuteUpdateAsync(set => set
            .SetProperty(r => r.CodeVerifier, (string?)null)
            .SetProperty(r => r.Nonce, (string?)null)
            .SetProperty(r => r.ResultError, error), cancellationToken);
        return new Outcome(error);
    }

    public async Task<(GoogleSignInCompleteResponse? Response, string? Error, int StatusCode)> CompleteAsync(
        GoogleSignInCompleteRequest request, CancellationToken cancellationToken = default)
    {
        // A missing or stale confirmation rolls the redemption back. A successful registration consumes the ticket in the same transaction.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var redeemed = await RedeemAsync(request, linkUserId: null, cancellationToken);
        if (redeemed?.ResultSubject is not { } subject)
            return (null, TicketGoneText, 400);

        User? user;
        if (redeemed.PendingRegistrationEmail is { } email)
        {
            var policy = await organizers.GetRegistrationPolicyAsync(cancellationToken);
            if (!RegistrationNotice.Matches(policy, request.Confirmation))
                return (null, RegistrationNotice.ConfirmationRequired, 409);
            if (await signInSettings.GetGoogleClientAsync(cancellationToken) is null)
                return (null, TicketGoneText, 400);

            user = await db.Users.FromSql($"""SELECT * FROM "Users" WHERE "Email" = {email} FOR UPDATE""")
                .SingleOrDefaultAsync(cancellationToken);
            if (user?.Id != redeemed.ResultUserId || user?.SecurityStamp != redeemed.UserSecurityStamp ||
                user is not null && (user.DeletedAt is not null || user.EmailVerifiedAt is not null ||
                    user.Role is not (UserRole.Parent or UserRole.Organizer) || await OwnsDataAsync(user.Id, cancellationToken)))
                return (null, TicketGoneText, 400);

            user = await RegisterParentAsync(user, email, subject, policy, UtcNow, cancellationToken);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return (null, TicketGoneText, 400);
            }
            await db.ExternalSignInRequests.Where(r => r.Id == redeemed.Id).ExecuteUpdateAsync(set => set
                .SetProperty(r => r.ResultUserId, user.Id)
                .SetProperty(r => r.PendingRegistrationEmail, (string?)null), cancellationToken);
        }
        else
        {
            user = await db.Users.FirstOrDefaultAsync(u => u.Id == redeemed.ResultUserId && u.DeletedAt == null, cancellationToken);
            if (user is null || user.Role != UserRole.Parent || user.EmailVerifiedAt is null || user.SecurityStamp != redeemed.UserSecurityStamp
                || !await db.ExternalLogins.AnyAsync(l => l.UserId == user.Id && l.Provider == ExternalLogin.Google && l.Subject == subject, cancellationToken))
                return (null, TicketGoneText, 400);
        }

        var session = await auth.StartSessionAsync(user, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (new GoogleSignInCompleteResponse
        {
            Token = session.Token,
            RefreshToken = session.RefreshToken,
            UserId = session.UserId,
            Email = session.Email,
            Role = session.Role,
            OrganizerId = session.OrganizerId,
            FullName = session.FullName,
            EventTypes = session.EventTypes,
            ReturnUrl = redeemed.ReturnUrl,
        }, null, 200);
    }

    public async Task<(string? Error, int StatusCode)> CompleteLinkAsync(Guid userId, GoogleSignInCompleteRequest request, CancellationToken cancellationToken = default)
    {
        var redeemed = await RedeemAsync(request, userId, cancellationToken);
        if (redeemed?.ResultSubject is not { } subject)
        {
            return (TicketGoneText, 400);
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        if (user is null || user.Role != UserRole.Parent)
        {
            return (OnlyParentText, 403);
        }

        // A reset or a change of the password since the linking started.
        if (user.SecurityStamp != redeemed.UserSecurityStamp)
        {
            return (TicketGoneText, 400);
        }

        var existing = await db.ExternalLogins.Where(l => l.Provider == ExternalLogin.Google && (l.Subject == subject || l.UserId == userId))
            .Select(l => new { l.UserId, l.Subject }).ToListAsync(cancellationToken);
        if (existing.Any(l => l.UserId == userId && l.Subject == subject))
        {
            return (null, 204);
        }

        if (existing.Count > 0)
        {
            return (existing.Any(l => l.UserId == userId) ? AlreadyLinkedText : GoogleSignInErrors.TextOf(GoogleSignInErrors.LinkedElsewhere), 409);
        }

        try
        {
            Link(userId, subject, UtcNow);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return (GoogleSignInErrors.TextOf(GoogleSignInErrors.LinkedElsewhere), 409);
        }

        logger.LogInformation("User {UserId} linked a Google account.", userId);
        return (null, 204);
    }

    /// <summary>
    /// Spends the ticket of a finished callback: it must exist, be fresh, unspent, carry no refusal, belong to the binding of the tab (compared in constant
    /// time) and to the kind of the call (a sign-in, or the linking of this user). A wrong binding does not spend it. Null for anything else, all alike.
    /// </summary>
    private async Task<ExternalSignInRequest?> RedeemAsync(GoogleSignInCompleteRequest request, Guid? linkUserId, CancellationToken cancellationToken)
    {
        if (!OAuthTokens.IsValidChallenge(request.Ticket) || !OAuthTokens.IsValidChallenge(request.Binding))
        {
            return null;
        }

        var now = UtcNow;
        var ticketHash = OAuthTokens.Hash(request.Ticket);
        var found = await db.ExternalSignInRequests.AsNoTracking().FirstOrDefaultAsync(r => r.TicketHash == ticketHash, cancellationToken);
        if (found is null || found.ConsumedAt is not null || found.ResultError is not null || !(found.TicketExpiresAt > now)
            || (found.ResultUserId is null && found.PendingRegistrationEmail is null)
            || found.LinkUserId != linkUserId
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(found.BindingHash), Encoding.ASCII.GetBytes(OAuthTokens.Hash(request.Binding))))
        {
            return null;
        }

        var spent = await db.ExternalSignInRequests
            .Where(r => r.Id == found.Id && r.ConsumedAt == null && r.TicketExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ConsumedAt, now), cancellationToken);
        return spent == 1 ? found : null;
    }

    public async Task<(string? Error, int StatusCode)> UnlinkAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        if (user is null)
        {
            return ("Uživatel není přihlášen.", 401);
        }

        if (!user.HasPassword)
        {
            return (NoPasswordText, 409);
        }

        var removed = await db.ExternalLogins.Where(l => l.UserId == userId && l.Provider == ExternalLogin.Google).ExecuteDeleteAsync(cancellationToken);
        if (removed > 0)
        {
            logger.LogInformation("User {UserId} unlinked the Google account.", userId);
        }

        return (null, 204);
    }

    public async Task<SignInMethodsResponse?> GetSignInMethodsAsync(Guid userId, DateTime? authenticatedAt, CancellationToken cancellationToken = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        if (user is null)
        {
            return null;
        }

        return new SignInMethodsResponse
        {
            HasPassword = user.HasPassword,
            GoogleLinked = await db.ExternalLogins.AnyAsync(l => l.UserId == userId && l.Provider == ExternalLogin.Google, cancellationToken),
            GoogleAvailable = user.Role == UserRole.Parent && await signInSettings.IsGoogleOnAsync(cancellationToken),
            RecentSignIn = RecentSignIn.Is(authenticatedAt, UtcNow),
        };
    }

    /// <summary>Google is the authority of the address: its own mail, or a domain of Google Workspace (the claim <c>hd</c>).</summary>
    public static bool IsAuthoritative(GoogleIdentity identity) =>
        identity.EmailVerified
        && (identity.Email.Trim().EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(identity.HostedDomain));

    /// <summary>
    /// An account whose way in is Google: a password nobody knows (so the login with a password never succeeds), a new security stamp (every token and code of
    /// before stops), <c>HasPassword</c> false until the parent sets one.
    /// </summary>
    private void WithoutPassword(User user, DateTime now)
    {
        user.PasswordHash = passwords.HashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        user.HasPassword = false;
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = now;
    }

    /// <summary>Whether the account holds anything only a signed-in session makes: applications, events of its organization, keys of the REST API, AI connections.</summary>
    private async Task<bool> OwnsDataAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Applications.AnyAsync(a => a.ParentId == userId, cancellationToken)
        || await db.Camps.AnyAsync(c => db.Organizers.Any(o => o.Id == c.OrganizerId && o.UserId == userId), cancellationToken)
        || await db.ApiKeys.AnyAsync(k => k.UserId == userId, cancellationToken)
        || await db.McpGrants.AnyAsync(g => g.UserId == userId, cancellationToken);

    private void Link(Guid userId, string subject, DateTime now) =>
        db.ExternalLogins.Add(new ExternalLogin
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Provider = ExternalLogin.Google,
            Subject = subject,
            CreatedAt = now,
            LastUsedAt = now,
        });

    /// <summary>A path of the application to return to; anything else (another site, a scheme, a backslash, a control character) is dropped.</summary>
    public static string? LocalPath(string? url)
    {
        if (string.IsNullOrEmpty(url) || url.Length > ExternalSignInRequest.ReturnUrlMaxLength || url[0] != '/'
            || (url.Length > 1 && url[1] is '/' or '\\') || url.Any(c => c == '\\' || char.IsControl(c)))
        {
            return null;
        }

        return Uri.TryCreate(url, UriKind.Relative, out _) ? url : null;
    }
}

/// <summary>The return from Google, for the endpoint of the callback (not in the OpenAPI contract, so not on the interface of the controllers).</summary>
public interface IGoogleSignInCallback
{
    Task<string> CallbackAsync(string? state, string? code, string? error, CancellationToken cancellationToken = default);
}
