using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Tabormat.Api.RateLimiting;

/// <summary>The limits of the mailbox of an organizer whose requests are expensive: reading raw messages and sending through the organization's SMTP server (D-098).</summary>
public static class InboxRateLimits
{
    /// <summary>A download of an attachment or of the source of a message reads the raw message and holds the decoded part in memory.</summary>
    public const string Download = "inbox-download";

    /// <summary>The answer from the mailbox goes out through the outbox and the organization's SMTP server, whose reputation and provider quota it spends: a budget per user (<see cref="InboxReplyBudget"/>), not per message.</summary>
    public const string ReplyError = "Odeslali jste příliš mnoho odpovědí ze schránky. Zkuste to znovu za chvíli.";

    public const string DownloadError = "Stahujete nebo ukládáte příliš mnoho příloh najednou. Počkejte, až se dokončí předchozí.";
}

/// <summary>The limit of adding a file to an application by hand (B-290, B-291, D-103): every upload is read into memory, checked and kept on the disk.</summary>
public static class ApplicationFileRateLimits
{
    public const string Upload = "application-file-upload";

    public const string UploadError = "Přidáváte soubory příliš rychle. Zkuste to znovu za chvíli.";
}

public static class ConversationRateLimits
{
    public const string Send = "conversation-message";
    public const string Download = "conversation-download";
}

/// <summary>The passkeys a parent starts to add: every start keeps the options of a ceremony on the server.</summary>
public static class PasskeyRateLimits
{
    public const string Register = "passkey-register";

    public const string RegisterError = "Přidáváte přístupové klíče příliš rychle. Zkuste to znovu za chvíli.";
}

/// <summary>The linking of a Google account a parent starts: every start stores a one-time request on the server and reads the secret of the Google client.</summary>
public static class GoogleLinkRateLimits
{
    public const string Start = "google-link-start";

    public const string StartError = "Propojení s Googlem zkoušíte příliš rychle. Zkuste to znovu za chvíli.";
}

/// <summary>
/// A rate limit of a signed-in user (the budget belongs to the account, which cannot be changed, not to an address, which can), whose refusal is
/// <c>429</c> with <c>{ "error": "…" }</c> in Czech like the refusals of the services, and <c>Retry-After</c> where the limiter knows it. The limiter
/// runs after the authentication; a request without a signed-in user is not limited here (the authorization refuses it before anything is spent).
/// </summary>
public sealed class UserRateLimiterPolicy : IRateLimiterPolicy<string>
{
    private readonly string _name;
    private readonly Func<string, RateLimitPartition<string>> _partitionOf;
    private readonly string _error;

    private UserRateLimiterPolicy(string name, Func<string, RateLimitPartition<string>> partitionOf, string error)
    {
        _name = name;
        _partitionOf = partitionOf;
        _error = error;
    }

    /// <summary>At most <paramref name="permitLimit"/> requests per <paramref name="window"/> of one user, no queue.</summary>
    public static UserRateLimiterPolicy FixedWindow(string name, int permitLimit, TimeSpan window, string error) =>
        new(name, key => RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = window,
            QueueLimit = 0
        }), error);

    /// <summary>At most <paramref name="permitLimit"/> requests of one user in progress at the same time, no queue.</summary>
    public static UserRateLimiterPolicy Concurrency(string name, int permitLimit, string error) =>
        new(name, key => RateLimitPartition.GetConcurrencyLimiter(key, _ => new ConcurrencyLimiterOptions
        {
            PermitLimit = permitLimit,
            QueueLimit = 0
        }), error);

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => async (context, cancellationToken) =>
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        await response.WriteAsJsonAsync(new { error = _error }, cancellationToken);
    };

    public RateLimitPartition<string> GetPartition(HttpContext httpContext) =>
        httpContext.User.Identity?.IsAuthenticated == true && httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value is { } userId
            ? _partitionOf($"{_name}:{userId}")
            : RateLimitPartition.GetNoLimiter("anonymous");
}
