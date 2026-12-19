using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// The test of an organizer's own SMTP server (D-097) with MailKit: the same way the e-mail worker sends (D-095) so that a passed test means the
/// worker can send too. The host passes <see cref="IExternalMailHostPolicy"/> and the connection goes to the address it checked, TLS is required
/// (only the dev/e2e relaxation lets a STARTTLS server without it through), every step is bounded. The text the server answers never leaves here:
/// the log gets the category, the type of the failure and the SMTP codes, the caller the category.
/// </summary>
public sealed class MailKitOwnSmtpTester(IExternalMailHostPolicy hostPolicy, ILogger<MailKitOwnSmtpTester> logger) : IOwnSmtpTester
{
    /// <summary>A limit for the connection and for the answer to each command.</summary>
    public static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(15);

    /// <summary>A limit for the whole test, so a server that answers every command just in time cannot hold the request.</summary>
    public static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(45);

    public async Task<OwnSmtpTestResult> TestAsync(OwnSmtpTestRequest request, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TotalTimeout);

        try
        {
            var message = BuildMessage(request);
            var endpoint = await hostPolicy.ValidateAsync(request.Host, request.Port, MailProtocol.Smtp, deadline.Token);

            using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            connectDeadline.CancelAfter(StepTimeout);
            using var socket = await MailSocketConnector.ConnectAsync(endpoint, connectDeadline.Token);

            using var client = new ExternalSmtpClient { Timeout = (int)StepTimeout.TotalMilliseconds };
            await client.ConnectAsync(socket, endpoint.Host, endpoint.Port, SecurityOf(request.Security), deadline.Token);
            if (!string.IsNullOrEmpty(request.Username))
            {
                await client.AuthenticateAsync(request.Username, request.Password ?? string.Empty, deadline.Token);
            }

            await client.SendAsync(message, deadline.Token);

            // The server has the message; a failed goodbye does not make the test fail.
            try
            {
                await client.DisconnectAsync(true, deadline.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug("Disconnecting from the own SMTP after the test failed ({Failure})", Describe(ex));
            }

            return OwnSmtpTestResult.Passed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (MailHostNotAllowedException ex)
        {
            logger.LogInformation("The own SMTP of a test is not allowed ({Reason})", ex.Reason);
            return OwnSmtpTestResult.Failed(EmailEventCategories.HostNotAllowed);
        }
        catch (FormatException ex)
        {
            // An address of the message that MimeKit cannot read: nothing was connected.
            logger.LogInformation("The own SMTP test has an unusable address ({Failure})", Describe(ex));
            return OwnSmtpTestResult.Failed(EmailEventCategories.InvalidTransport);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var category = Categorize(ex);
            logger.LogInformation("The own SMTP test failed ({Category}, {Failure})", category, Describe(ex));
            return OwnSmtpTestResult.Failed(category);
        }
    }

    private static MimeMessage BuildMessage(OwnSmtpTestRequest request)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(request.FromName ?? string.Empty, request.FromEmail));
        message.To.Add(MailboxAddress.Parse(request.Recipient));
        message.Headers.Add("Auto-Submitted", "auto-generated");
        if (request.VerificationCode is { } code)
        {
            message.Subject = $"Ověřovací kód pro první nastavení: {code}";
            message.Body = new TextPart("plain")
            {
                Text = $"Kód pro dokončení prvního nastavení aplikace: {code}\r\n\r\n" +
                       "Tento e-mail odeslala aplikace přes váš SMTP server. Dorazil-li vám, server funguje a adresa je vaše; zadejte kód v nastavení.\r\n" +
                       "Pokud nastavení nezakládáte, e-mail ignorujte.\r\n"
            };
            return message;
        }

        message.Subject = "Zkušební e-mail z aplikace";
        message.Body = new TextPart("plain")
        {
            Text = "Tento e-mail odeslala aplikace přes váš SMTP server, aby ověřila jeho nastavení.\r\n\r\n" +
                   "Dorazil-li vám, je všechno v pořádku a rodičům teď můžete posílat e-maily z vaší adresy. Nemusíte nic dělat.\r\n"
        };
        return message;
    }

    /// <summary>TLS is required (<see cref="MailTransportSecurity"/>). Only the dev/e2e relaxation lets a STARTTLS server that does not offer it through (test servers have no certificate).</summary>
    private SecureSocketOptions SecurityOf(OwnSmtpSecurity security) =>
        MailTransportSecurity.Of(security == OwnSmtpSecurity.SslOnConnect, hostPolicy.IsRelaxed);

    /// <summary>What a failure was, for the log: the type, for a refused SMTP command its codes (the text of the answer is the server's and stays out).</summary>
    private static string Describe(Exception ex) =>
        ex is SmtpCommandException command ? $"{command.GetType().Name} {command.ErrorCode} {(int)command.StatusCode}" : ex.GetType().Name;

    /// <summary>
    /// The category of a failure of the organizer's server. The same mapping as <c>OwnSmtpMailer.Categorize</c> of the e-mail worker (D-095; a copy
    /// because the worker references no project, kept in step by <c>OwnSmtpCategoryContractTests</c>).
    /// </summary>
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
