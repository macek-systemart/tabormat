using System.Net.Sockets;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// What one try of the organizer's own SMTP came to: the e-mail went out (<see cref="Sent"/>, with the id the server answered), or it did not
/// (<see cref="FailureCategory"/> says why, a text of <see cref="EmailEventCategories"/>; <see cref="Failure"/> is what may be kept of it, never a
/// text of the server). A <see cref="RetryAfter"/> means nothing was tried: the circuit breaker of the server is open.
/// </summary>
public readonly record struct OwnSmtpResult(bool Sent, string? ProviderMessageId, string? FailureCategory, string? Failure = null, TimeSpan? RetryAfter = null)
{
    public static OwnSmtpResult Delivered(string? providerMessageId) => new(true, providerMessageId, null);
    public static OwnSmtpResult Failed(string category, string failure, TimeSpan? retryAfter = null) => new(false, null, category, failure, retryAfter);
}

/// <summary>
/// One attempt to send an e-mail through the organizer's own SMTP server (<see cref="EmailMessage.Transport"/>, D-095). Everything about
/// the server is the organizer's input and so untrusted: the host passes <see cref="IExternalMailHostPolicy"/> and the connection goes to the
/// address it checked, the password is decrypted only here, TLS is required (the password is never sent in the clear), the attempt has
/// short time limits and one failure opens the circuit breaker of that server (<see cref="OwnSmtpCircuitBreaker"/>).
/// <para>
/// A failure of the organizer's server itself (a connection, TLS, login, timeout, a refused sender or a refused message, a host the guard does
/// not allow, a password that cannot be read) is a <see cref="OwnSmtpResult.Failed"/> result with its category: there is no other way out, the
/// dispatcher tries the e-mail again later. A refusal of the recipient is not a result but an exception, so that the dispatcher decides by its
/// codes (a permanent refusal fails the e-mail, a temporary one is retried). A refusal that only looks like one, a policy of the organizer's
/// server (<c>5.7.x</c>, "relaying denied"), is the server's fault and a result.
/// </para>
/// </summary>
public sealed partial class OwnSmtpMailer(
    IOptions<OwnSmtpSettings> options,
    IExternalMailHostPolicy hostPolicy,
    ISecretProtector secrets,
    OwnSmtpCircuitBreaker breaker,
    Func<ISmtpClientWrapper> clientFactory,
    ILogger<OwnSmtpMailer> logger)
{
    // A refusal of an address says 5.1.x (bad destination); 4.7.x and 5.7.x are policy, "relay" is an old spelling of the same. The word
    // "relay" counts only as a word: not inside an address (relay@x.cz, user@relay.x.cz, mail.relay.x.cz), which a server echoes in a 5.1.1.
    [GeneratedRegex(@"\b[45]\.7\.\d{1,3}\b|(?<![\w.@-])relay(?:ing|ed)?(?![\w@-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ServerPolicyPattern();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex AngleBracketsPattern();

    // The enhanced status code of the answer (5.1.1): numbers only, the one part of the answer that is safe to keep.
    [GeneratedRegex(@"\b[245]\.\d{1,3}\.\d{1,3}\b")]
    private static partial Regex EnhancedStatusCodePattern();

    /// <summary>
    /// Sends <paramref name="message"/> through its transport. <paramref name="buildMime"/> builds the MIME message for a given sender;
    /// its <see cref="InvalidEmailMessageException"/> (an invalid recipient or attachment) is the message's fault and passes through.
    /// </summary>
    /// <exception cref="SmtpCommandException">The server refused a recipient (and it is not a policy of the server).</exception>
    public async Task<OwnSmtpResult> TrySendAsync(EmailMessage message, Func<MailboxAddress, MimeMessage> buildMime, CancellationToken cancellationToken)
    {
        var transport = message.Transport!;
        if (!TryReadTransport(transport, out var sender))
        {
            logger.LogWarning("The own SMTP of email {MessageId} is unusable (host, port or sender address)", message.MessageId);
            return OwnSmtpResult.Failed(EmailEventCategories.InvalidTransport, "unusable transport");
        }

        // Fails with InvalidEmailMessageException for a message that is itself unsendable; no server would take it.
        var mime = buildMime(sender);

        string password = string.Empty;
        if (!string.IsNullOrEmpty(transport.Username))
        {
            try
            {
                password = secrets.Decrypt(transport.PasswordCipher);
            }
            catch (SecretProtectionException ex)
            {
                logger.LogWarning("The password of the own SMTP of email {MessageId} cannot be read ({Failure})", message.MessageId, ex.Failure);
                return OwnSmtpResult.Failed(
                    ex.Failure == SecretProtectionFailure.NotConfigured ? EmailEventCategories.SecretsNotConfigured : EmailEventCategories.PasswordUnavailable,
                    $"password {ex.Failure}");
            }
        }

        var key = OwnSmtpCircuitBreaker.KeyFor(transport.Host, transport.Port, transport.Username);
        var admission = breaker.TryEnter(key);
        if (!admission.Allowed)
        {
            logger.LogInformation("The own SMTP {Host}:{Port} failed recently ({Category}), email {MessageId} waits without trying it",
                transport.Host.Trim(), transport.Port, admission.OpenCategory, message.MessageId);
            return OwnSmtpResult.Failed(admission.OpenCategory ?? EmailEventCategories.Unknown, "circuit breaker open", admission.RetryAfter);
        }

        var settings = options.Value;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TotalTimeoutSeconds)));

        try
        {
            var response = await SendOnceAsync(transport, mime, password, settings, deadline.Token);
            breaker.RecordSuccess(key);
            return OwnSmtpResult.Delivered(ProviderMessageIdParser.Parse(response));
        }
        catch (MailHostNotAllowedException ex)
        {
            // Nothing was connected, so the server told nothing: no breaker.
            breaker.Release(key);
            logger.LogWarning("The own SMTP {Host}:{Port} of email {MessageId} is not allowed ({Reason})",
                transport.Host.Trim(), transport.Port, message.MessageId, ex.Reason);
            return OwnSmtpResult.Failed(EmailEventCategories.HostNotAllowed, $"host not allowed ({ex.Reason})");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            breaker.Release(key);
            throw;
        }
        catch (SmtpCommandException ex) when (IsRecipientRefusal(ex))
        {
            // The server works and the login passed, it only does not take this recipient. The dispatcher logs the exception, so what goes on
            // is a copy without the text the organizer's server answered (an address of the recipient, sometimes more): the codes the
            // dispatcher decides by (permanent or not) stay.
            breaker.RecordSuccess(key);
            throw WithoutServerText(ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var category = Categorize(ex);
            breaker.RecordFailure(key, category);

            // The exception itself stays out of the log: its text is what the organizer's server (or the network in between) answered, so
            // it can name the login and is not ours to write into a log. The type and the SMTP codes say what happened.
            var failure = Describe(ex);
            logger.LogWarning("The own SMTP {Host}:{Port} failed for email {MessageId} ({Category}, {Failure}); " +
                              "e-mails of that server wait for {Minutes} minutes",
                transport.Host.Trim(), transport.Port, message.MessageId, category, failure, settings.BreakerMinutes);
            return OwnSmtpResult.Failed(category, failure);
        }
    }

    private async Task<string?> SendOnceAsync(
        EmailTransport transport, MimeMessage mime, string password, OwnSmtpSettings settings, CancellationToken cancellationToken)
    {
        var endpoint = await hostPolicy.ValidateAsync(transport.Host, transport.Port, MailProtocol.Smtp, cancellationToken);

        // Connecting to the checked address; the name goes to MailKit only for the TLS server name and the certificate check.
        using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectDeadline.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds)));
        using var socket = await MailSocketConnector.ConnectAsync(endpoint, connectDeadline.Token);

        using var client = clientFactory();
        client.Timeout = Math.Max(1, settings.TimeoutSeconds) * 1000;

        await client.ConnectAsync(socket, endpoint.Host, endpoint.Port, SecurityOf(transport.Security), cancellationToken);
        if (!string.IsNullOrEmpty(transport.Username))
        {
            await client.AuthenticateAsync(transport.Username, password, cancellationToken);
        }

        var response = await client.SendAsync(mime, cancellationToken);

        // The server has the message. A failure of the goodbye must not turn a delivered e-mail into a failed one that is sent again.
        try
        {
            await client.DisconnectAsync(true, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug("Disconnecting from the own SMTP after sending failed ({Failure})", Describe(ex));
        }

        return response;
    }

    /// <summary>TLS is required (<see cref="MailTransportSecurity"/>). Only the dev/e2e relaxation lets a STARTTLS server that does not offer it through (test servers have no certificate).</summary>
    private SecureSocketOptions SecurityOf(EmailTransportSecurity security) =>
        MailTransportSecurity.Of(security == EmailTransportSecurity.SslOnConnect, hostPolicy.IsRelaxed);

    private static bool TryReadTransport(EmailTransport transport, out MailboxAddress sender)
    {
        sender = null!;
        if (string.IsNullOrWhiteSpace(transport.Host) || transport.Port is < 1 or > 65535
            || !Enum.IsDefined(transport.Security) || string.IsNullOrWhiteSpace(transport.FromEmail))
        {
            return false;
        }

        try
        {
            sender = new MailboxAddress(transport.FromName ?? string.Empty, transport.FromEmail);
            return !string.IsNullOrEmpty(sender.Domain);
        }
        catch (ParseException)
        {
            return false;
        }
    }

    /// <summary>
    /// The server refused a recipient for a reason that is the recipient's: 5.1.x, a plain "no such user". A refusal that names a policy of
    /// the server itself (4.7.x/5.7.x, "relay") is its misconfiguration, not a verdict on the recipient.
    /// </summary>
    internal static bool IsRecipientRefusal(SmtpCommandException ex) =>
        ex.ErrorCode == SmtpErrorCode.RecipientNotAccepted && !ServerPolicyPattern().IsMatch(AngleBracketsPattern().Replace(ex.Message ?? string.Empty, " "));

    /// <summary>
    /// The same refusal (error code and status code, which <c>EmailOutboxDispatcher.IsPermanentFailure</c> reads) with a message of our own:
    /// the status codes and nothing the server wrote, no mailbox and no inner exception.
    /// </summary>
    internal static SmtpCommandException WithoutServerText(SmtpCommandException ex)
    {
        var enhanced = EnhancedStatusCodePattern().Match(ex.Message ?? string.Empty);
        var codes = enhanced.Success ? $"SMTP {(int)ex.StatusCode}, {enhanced.Value}" : $"SMTP {(int)ex.StatusCode}";
        return new SmtpCommandException(ex.ErrorCode, ex.StatusCode, $"The organizer's SMTP server refused the recipient ({codes}).");
    }

    /// <summary>What a failure was, for the log and the outbox: the type, for a refused SMTP command its codes (the text of the answer is the server's and stays out).</summary>
    internal static string Describe(Exception ex) =>
        ex is SmtpCommandException command ? $"{command.GetType().Name} {command.ErrorCode} {(int)command.StatusCode}" : ex.GetType().Name;

    /// <summary>The category of a failure of an SMTP server for the delivery report and the breaker.</summary>
    internal static string Categorize(Exception ex) => ex switch
    {
        OperationCanceledException or TimeoutException => EmailEventCategories.Timeout,
        SocketException { SocketErrorCode: SocketError.TimedOut } => EmailEventCategories.Timeout,
        SocketException => EmailEventCategories.ConnectionFailed,
        SslHandshakeException or System.Security.Authentication.AuthenticationException => EmailEventCategories.TlsFailed,
        MailKit.Security.AuthenticationException or ServiceNotAuthenticatedException => EmailEventCategories.AuthenticationFailed,
        // MailKit: "The SMTP server does not support the STARTTLS extension." (TLS is required, so that is a TLS failure) and
        // "The SMTP server does not support authentication." / "... any of the supported authentication mechanisms." (a login is set, the server has none).
        NotSupportedException when ex.Message.Contains("STARTTLS", StringComparison.OrdinalIgnoreCase) => EmailEventCategories.TlsFailed,
        NotSupportedException when ex.Message.Contains("authentication", StringComparison.OrdinalIgnoreCase) => EmailEventCategories.AuthenticationFailed,
        SmtpCommandException => EmailEventCategories.ServerRejected,
        ProtocolException => EmailEventCategories.ProtocolError,
        IOException => EmailEventCategories.ConnectionFailed,
        _ => EmailEventCategories.Unknown
    };
}
