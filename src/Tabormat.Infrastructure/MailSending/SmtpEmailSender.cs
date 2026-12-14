using MailKit.Security;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// Sends one e-mail: through the organizer's own SMTP server when the message carries its <see cref="EmailMessage.Transport"/>, otherwise through the SMTP
/// server of the instance (<c>Smtp__*</c>). The dispatcher chooses the way (<c>MailRouteResolver</c>) and a failure throws; nothing falls back to
/// another server, and an e-mail is never dropped silently: with no server to send through there is no call.
/// </summary>
public class SmtpEmailSender : IEmailSender
{
    private readonly SmtpSettings _settings;
    private readonly ILogger<SmtpEmailSender> _logger;
    private readonly Func<ISmtpClientWrapper> _clientFactory;
    private readonly OwnSmtpMailer? _ownSmtp;
    private readonly IBrandingService? _branding;
    private readonly SecureSocketOptions _instanceSecurity;

    /// <param name="ownSmtp">
    /// Sends the e-mails that name the organizer's own SMTP (<see cref="EmailMessage.Transport"/>, D-095). Without it (tests of the instance path)
    /// such an e-mail fails as <see cref="EmailEventCategories.SecretsNotConfigured"/>.
    /// </param>
    /// <param name="branding">
    /// The brand of the instance, the name of the sender when <c>Smtp:FromName</c> is empty. Without it (tests of the instance path) that name is the name of the software.
    /// </param>
    /// <param name="environment">
    /// Where the API runs: only a local stack (<see cref="StrictConfiguration"/>: Development, E2E, the integration tests) sends through an SMTP
    /// server of the instance without STARTTLS (Mailpit). Without it the sender is strict.
    /// </param>
    public SmtpEmailSender(
        IOptions<SmtpSettings> settings, ILogger<SmtpEmailSender> logger, Func<ISmtpClientWrapper> clientFactory, OwnSmtpMailer? ownSmtp = null,
        IBrandingService? branding = null, IHostEnvironment? environment = null)
    {
        _settings = settings.Value;
        _logger = logger;
        _clientFactory = clientFactory;
        _ownSmtp = ownSmtp;
        _branding = branding;
        _instanceSecurity = InstanceSecurityOf(_settings.UseSsl, environment?.EnvironmentName);
    }

    /// <summary>
    /// How the connection to the SMTP server of the instance is secured: <c>Smtp:UseSsl</c> is TLS from the first byte (465), otherwise STARTTLS
    /// that is required, so a server without it gets no password and no e-mail in plain text. Only a local environment lets a server without
    /// STARTTLS through; no environment counts as strict.
    /// </summary>
    internal static SecureSocketOptions InstanceSecurityOf(bool useSsl, string? environmentName) =>
        MailTransportSecurity.Of(useSsl, allowWithoutTls: environmentName is not null && !StrictConfiguration.Applies(environmentName));

    /// <exception cref="EmailSendException">The SMTP server of the organizer failed (or its breaker is open).</exception>
    /// <exception cref="InvalidEmailMessageException">The message itself cannot be sent.</exception>
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        // The organizer's own SMTP: one try; what it cannot do, nobody else does for it.
        if (message.Transport is not null)
        {
            if (_ownSmtp is null)
            {
                throw new EmailSendException(EmailEventCategories.SecretsNotConfigured, "own SMTP not available");
            }

            var own = await _ownSmtp.TrySendAsync(message, sender => BuildMimeMessage(message, sender), cancellationToken);
            if (!own.Sent)
            {
                throw new EmailSendException(own.FailureCategory ?? EmailEventCategories.Unknown, own.Failure ?? "failed", own.RetryAfter);
            }

            LogSent(message, "through the organizer's own SMTP");
            return new EmailSendResult(EmailRoute.OwnSmtp, own.ProviderMessageId);
        }

        if (!_settings.IsConfigured)
        {
            // The dispatcher does not send without a way out (the e-mail waits for the mail to be set up), so this is a bug, not a state.
            throw new InvalidOperationException("The instance has no SMTP server (Smtp:Host) and the e-mail names no organizer's SMTP.");
        }

        var mimeMessage = BuildMimeMessage(message, ResolveSender(await SenderNameAsync(cancellationToken)));

        using var client = _clientFactory();
        client.Timeout = _settings.TimeoutSeconds * 1000;

        await client.ConnectAsync(_settings.Host, _settings.Port, _instanceSecurity, cancellationToken);

        if (!string.IsNullOrEmpty(_settings.Username))
        {
            await client.AuthenticateAsync(_settings.Username, _settings.Password, cancellationToken);
        }

        var response = await client.SendAsync(mimeMessage, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);

        LogSent(message, "through the SMTP server of the instance");
        return new EmailSendResult(EmailRoute.Instance, ProviderMessageIdParser.Parse(response));
    }

    // Personal data stay out of Information logs (B11/C13): masked recipient, the subject (it names the camp and the
    // application state) only at Debug.
    private void LogSent(EmailMessage message, string route)
    {
        _logger.LogInformation("Email {MessageId} sent to {Recipient} {Route}", message.MessageId, EmailAddressMasking.Mask(message.To), route);
        _logger.LogDebug("Email {MessageId} had subject '{Subject}'", message.MessageId, message.Subject);
    }

    /// <summary>
    /// Sestaví MIME zprávu. Neplatná data zprávy (příjemce, příloha) hlásí jako
    /// <see cref="InvalidEmailMessageException"/> (trvalá chyba); neplatná adresa odesílatele z konfigurace je
    /// <see cref="InvalidOperationException"/> — po opravě konfigurace musí zprávy odejít, ne skončit jako selhaná.
    /// Neplatnou adresu Reply-To (kontaktní e-mail pořadatele) vynechá s varováním v logu a zprávu sestaví bez ní.
    /// Odesílatelem je globální <c>Smtp:FromEmail</c> se jménem <c>Smtp:FromName</c> (prázdné = jméno softwaru; při odeslání
    /// <see cref="SendAsync"/> název organizace instance); <c>Message-Id</c> je
    /// <c>{MessageId:N}@{doména odesílatele}</c>. Hlavičky zprávy projdou jen z allow-listu (<see cref="IsAllowedHeader"/>).
    /// </summary>
    internal MimeMessage BuildMimeMessage(EmailMessage message) =>
        BuildMimeMessage(message, ResolveSender(string.IsNullOrWhiteSpace(_settings.FromName) ? BrandInfo.SoftwareName : _settings.FromName));

    /// <summary>The same message from <paramref name="sender"/>: the one of the instance (see above) or the organizer's own SMTP address (D-095).</summary>
    internal MimeMessage BuildMimeMessage(EmailMessage message, MailboxAddress sender)
    {
        var mimeMessage = new MimeMessage();
        mimeMessage.From.Add(sender);
        mimeMessage.MessageId = $"{message.MessageId:N}@{sender.Domain}";

        try
        {
            mimeMessage.To.Add(new MailboxAddress(message.ToName, message.To));
        }
        catch (ParseException ex)
        {
            throw new InvalidEmailMessageException("The recipient address is not a valid e-mail address.", ex);
        }

        mimeMessage.Subject = message.Subject;

        ApplyThreadHeaders(mimeMessage, message);
        ApplyHeaders(mimeMessage, message);

        if (!string.IsNullOrWhiteSpace(message.ReplyTo))
        {
            try
            {
                mimeMessage.ReplyTo.Add(new MailboxAddress(message.ReplyToName ?? message.ReplyTo, message.ReplyTo));
            }
            catch (ParseException)
            {
                // The Reply-To is the organizer's contact e-mail: a typo in it must not make the organizer's
                // e-mails undeliverable - the recipient gets the e-mail, only replies go to the sender address.
                _logger.LogWarning(
                    "The Reply-To address of email {MessageId} is not a valid e-mail address, sending it without Reply-To",
                    message.MessageId);
            }
        }

        var bodyBuilder = new BodyBuilder
        {
            HtmlBody = message.Body,
            TextBody = HtmlToPlainText(message.Body)
        };

        foreach (var attachment in message.Attachments)
        {
            try
            {
                var bytes = Convert.FromBase64String(attachment.Base64Content);
                // A missing or malformed content type (multipart part without Content-Type) must not make
                // the message undeliverable forever - fall back to a generic binary attachment.
                var contentType = !string.IsNullOrWhiteSpace(attachment.ContentType) &&
                                  ContentType.TryParse(attachment.ContentType, out var parsed)
                    ? parsed
                    : new ContentType("application", "octet-stream");
                bodyBuilder.Attachments.Add(attachment.FileName, bytes, contentType);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException)
            {
                throw new InvalidEmailMessageException("An attachment of the message is invalid.", ex);
            }
        }

        mimeMessage.Body = bodyBuilder.ToMessageBody();
        return mimeMessage;
    }

    /// <summary>
    /// The name of the sender of the instance: <c>Smtp:FromName</c>, or when it is empty the name of the organization of the instance (its brand), so the
    /// parents read who writes to them; the name of the software when the instance has no brand (no organization yet, or several of them).
    /// </summary>
    private async Task<string> SenderNameAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(_settings.FromName))
        {
            return _settings.FromName;
        }

        return _branding is null ? BrandInfo.SoftwareName : (await _branding.GetAsync(cancellationToken)).DisplayName;
    }

    /// <summary>The sender of the message: the global address of the instance with <paramref name="name"/>.</summary>
    private MailboxAddress ResolveSender(string name)
    {
        try
        {
            return new MailboxAddress(name, _settings.FromEmail);
        }
        catch (ParseException ex)
        {
            throw new InvalidOperationException("Smtp:FromEmail is not a valid e-mail address.", ex);
        }
    }

    // A Message-Id of the thread (it comes from a received e-mail, so it is not trusted) that is not a plain id@host is left out:
    // the e-mail then only loses the threading, it is not undeliverable and the id cannot break the structure of the header.
    private void ApplyThreadHeaders(MimeMessage mimeMessage, EmailMessage message)
    {
        if (!string.IsNullOrWhiteSpace(message.InReplyTo) && !TryApplyMessageId(message.InReplyTo, id => mimeMessage.InReplyTo = id))
        {
            _logger.LogWarning("The In-Reply-To of email {MessageId} is not a valid Message-Id, sending it without", message.MessageId);
        }

        foreach (var reference in message.References ?? [])
        {
            if (!TryApplyMessageId(reference, id => mimeMessage.References.Add(id)))
            {
                _logger.LogWarning("A reference of email {MessageId} is not a valid Message-Id, sending it without", message.MessageId);
            }
        }
    }

    /// <summary>
    /// Hands the normalized id to <paramref name="apply"/>; false when it is not a plain id or MimeKit refuses it. MimeKit 5 checks the
    /// id with its own parser and throws <see cref="ArgumentException"/> (4.x wrote ids like <c>a@host..example</c> as they were).
    /// </summary>
    private static bool TryApplyMessageId(string? value, Action<string> apply)
    {
        if (!TryNormalizeMessageId(value, out var id))
        {
            return false;
        }

        try
        {
            apply(id);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The id without the angle brackets when it is <c>left@right</c> of the printable characters RFC 5322 allows in a Message-Id (no space, no line break).</summary>
    internal static bool TryNormalizeMessageId(string? value, out string id)
    {
        id = value?.Trim().Trim('<', '>') ?? string.Empty;
        return MessageIdPattern.IsMatch(id);
    }

    private static readonly System.Text.RegularExpressions.Regex MessageIdPattern = new(
        @"^[A-Za-z0-9!#$%&'*+/=?^_`{|}~.\-]{1,200}@[A-Za-z0-9!#$%&'*+/=?^_`{|}~.\-\[\]:]{1,255}\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private void ApplyHeaders(MimeMessage mimeMessage, EmailMessage message)
    {
        foreach (var (name, value) in message.Headers ?? [])
        {
            if (!IsAllowedHeader(name, value))
            {
                _logger.LogWarning("Header '{Header}' of email {MessageId} is not allowed, sending it without", name, message.MessageId);
                continue;
            }

            mimeMessage.Headers.Add(name, value);
        }
    }

    /// <summary>
    /// Only <c>Auto-Submitted</c> and <c>X-Tabormat-*</c> (the loop guards of the mailbox, D-088) pass; the name must be a plain
    /// header token and the value one line, so a message cannot add another header or break the structure of the message.
    /// </summary>
    internal static bool IsAllowedHeader(string? name, string? value) =>
        !string.IsNullOrEmpty(name) && HeaderName.IsMatch(name)
        && (name.Equals("Auto-Submitted", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("X-Tabormat-", StringComparison.OrdinalIgnoreCase))
        && value is not null && value.IndexOfAny(['\r', '\n']) < 0;

    private static readonly System.Text.RegularExpressions.Regex HeaderName = new(
        "^[A-Za-z0-9-]+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private const System.Text.RegularExpressions.RegexOptions TextOptions =
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant;

    // <a href="…">…</a> with a quoted address; the text may hold other tags (a bold name), never another link (a link in a link is no link).
    private static readonly System.Text.RegularExpressions.Regex HtmlLink = new(
        """<a\b[^>]*?\bhref\s*=\s*(?:"(?<url>[^"]*)"|'(?<url>[^']*)')[^>]*>(?<text>(?:(?!</a\s*>).)*)</a\s*>""",
        TextOptions | System.Text.RegularExpressions.RegexOptions.Singleline);

    private static readonly System.Text.RegularExpressions.Regex AnyHtmlTag = new("<[^>]+>");

    internal static string HtmlToPlainText(string html)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;

        var text = html;

        // The head (its <title> is the camp name), styles and scripts are not content: without this the title was glued
        // to the first line of the body.
        text = System.Text.RegularExpressions.Regex.Replace(text, @"<(head|style|script)\b[^>]*>.*?</\1\s*>", string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);

        // A link with an address the reader can use outside the mail reads „text (address)“ (D-107: a signature of links is read in the text part
        // too); where the text is the address (or the same after the scheme, a leading "www." and a closing slash), once. A mail or phone link is its text. Relative
        // and other addresses mean nothing in a text part and stay the text.
        text = HtmlLink.Replace(text, match => LinkAsText(System.Net.WebUtility.HtmlDecode(match.Groups["url"].Value), match.Groups["text"].Value));

        // Table cells of one row stay on one line, separated by a space („Částka k úhradě 4 500,00 Kč“), not glued together
        text = System.Text.RegularExpressions.Regex.Replace(text, @"</t[dh]>", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // Replace <br> with newlines
        text = System.Text.RegularExpressions.Regex.Replace(text, @"<br\s*/?>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // Add newlines after block-level closing tags
        text = System.Text.RegularExpressions.Regex.Replace(text, @"</(?:p|div|tr|h[1-6]|li|table)>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // Add separator before <hr> (with attributes too: the divider of the default signature carries a style)
        text = System.Text.RegularExpressions.Regex.Replace(text, @"<hr\b[^>]*>", "\n---\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // Strip remaining tags
        text = AnyHtmlTag.Replace(text, string.Empty);

        // Decode HTML entities
        text = System.Net.WebUtility.HtmlDecode(text);

        // A cell separator at the end of a line (the last cell of a row) is not content
        text = System.Text.RegularExpressions.Regex.Replace(text, @"[ \t]+\n", "\n");

        // Collapse multiple blank lines into at most two newlines
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\n{3,}", "\n\n");

        return text.Trim();
    }

    // The result goes through the tag stripping that follows, so the text and the address are written as the HTML they were: the address is
    // encoded again, and a "<" in it (it cannot be in a valid address) cannot start a tag.
    private static string LinkAsText(string url, string innerHtml)
    {
        var visible = System.Net.WebUtility.HtmlDecode(AnyHtmlTag.Replace(innerHtml, string.Empty)).Trim();
        var trimmed = url.Trim();

        if (trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
        {
            return visible.Length > 0 ? innerHtml : System.Net.WebUtility.HtmlEncode(trimmed[(trimmed.IndexOf(':') + 1)..]);
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return innerHtml;
        }

        var address = System.Net.WebUtility.HtmlEncode(trimmed);
        if (visible.Length == 0)
        {
            return address;
        }

        // The text of a link that shows its address is not repeated in brackets, whether it is written with the scheme and "www." or without them:
        // "www.tabor.cz" for "https://www.tabor.cz/" is the address once.
        return string.Equals(BareAddress(visible), BareAddress(trimmed), StringComparison.OrdinalIgnoreCase) ? innerHtml : $"{innerHtml} ({address})";
    }

    // An address without the scheme, a leading "www." and the closing slashes: what the person reads as "the address".
    private static string BareAddress(string value)
    {
        var bare = value.Trim();
        var scheme = bare.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            bare = bare[(scheme + 3)..];
        }

        return (bare.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? bare[4..] : bare).TrimEnd('/');
    }
}
