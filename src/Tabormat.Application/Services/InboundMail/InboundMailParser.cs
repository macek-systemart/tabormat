using System.Text;
using MimeKit;
using MimeKit.Text;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// Reads the headers, the text and the attachments of a parsed inbound message into <see cref="ParsedInboundMail"/> (D-096). Every
/// value goes through <see cref="InboundText"/> and is cut to the length of its column, so what comes out can be stored as it is.
/// Nothing here throws for a strange message: a header MimeKit cannot read is an empty value, text that cannot be decoded is empty
/// (the raw message is kept either way). Everything that needs the content of the parts is done here, before the message is handed
/// to the sender verification: that one may go on reading it after it has given up (D-094), so nothing else reads it afterwards.
/// </summary>
public static class InboundMailParser
{
    /// <summary>The most identifiers of <c>References</c> kept (the last ones: the chain of a long thread names the oldest first).</summary>
    public const int MaxThreadIds = 100;

    /// <summary>What is appended to a text body that was cut.</summary>
    public const string TruncationNote = "\n\n[Zpráva byla zkrácena. Celý původní text je ve zdroji zprávy.]";

    private const int MaxAddressListChars = 20_000;
    private const int MaxReferencesChars = 20_000;
    private const int MaxSubjectChars = 1_000;
    private const int MaxNameChars = 255;
    private const int MaxAddressChars = 320;
    private const int MaxContentTypeChars = 255;
    private const int MaxContentIdChars = 512;

    public static ParsedInboundMail Parse(MimeMessage message, InboundMailLimits limits)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(limits);

        var leaves = InboundMimeParts.Enumerate(message).ToList();
        var plain = leaves.OfType<TextPart>().FirstOrDefault(part => part.IsPlain && IsBody(part));
        var html = leaves.OfType<TextPart>().FirstOrDefault(part => part.IsHtml && IsBody(part));
        var (textBody, htmlBody) = Bodies(plain, html, limits);

        var from = Safe<MailboxAddress?>(() => message.From.Mailboxes.FirstOrDefault(), null) ?? Safe<MailboxAddress?>(() => message.Sender, null);
        var address = InboundText.Clean(from?.Address, singleLine: true);
        var replyTo = Addresses(Safe<InternetAddressList?>(() => message.ReplyTo, null));

        var inReplyToIds = InboundMessageIds.ExtractAll(Header(message, HeaderId.InReplyTo));
        var referenceIds = InboundMessageIds.ExtractAll(Header(message, HeaderId.References));
        if (referenceIds.Count > MaxThreadIds)
        {
            referenceIds = [.. referenceIds.Skip(referenceIds.Count - MaxThreadIds)];
        }

        var sentDate = Safe(() => message.Date, DateTimeOffset.MinValue);

        return new ParsedInboundMail
        {
            MessageId = InboundMessageIds.TryNormalize(Header(message, HeaderId.MessageId), out var messageId) ? messageId : null,
            InReplyTo = inReplyToIds.Count == 0 ? null : string.Join(' ', inReplyToIds),
            References = JoinReferences(referenceIds),
            InReplyToIds = inReplyToIds,
            ReferenceIds = [.. referenceIds.Reverse()],
            FromAddress = address.Length <= MaxAddressChars ? address : string.Empty,
            FromName = InboundText.Truncate(InboundText.Clean(from?.Name, singleLine: true), MaxNameChars),
            To = Addresses(Safe<InternetAddressList?>(() => message.To, null)),
            Cc = Addresses(Safe<InternetAddressList?>(() => message.Cc, null)),
            ReplyTo = replyTo.Length == 0 ? null : replyTo,
            Subject = InboundText.Truncate(InboundText.Clean(Safe<string?>(() => message.Subject, null), singleLine: true), MaxSubjectChars),
            SentDate = sentDate == DateTimeOffset.MinValue ? null : sentDate.UtcDateTime,
            TextBody = textBody,
            HtmlBody = htmlBody,
            Attachments = Attachments(leaves, plain, html),
            HasLoopHeader = message.Headers.Contains(InboundMailRules.NotificationHeader) || message.Headers.Contains(InboundMailRules.LoopHeader),
            AutoSubmitted = Header(message, "Auto-Submitted"),
            Precedence = Header(message, "Precedence"),
            IsReport = message.Body?.ContentType.IsMimeType("multipart", "report") == true,
        };
    }

    // A text part that is part of the message, not a file that happens to be text (<c>notes.txt</c>, an attached <c>.ics</c>).
    private static bool IsBody(TextPart part) => !part.IsAttachment && string.IsNullOrWhiteSpace(NameOf(part));

    private static string? NameOf(MimeEntity part) =>
        Safe<string?>(() => part is MimePart mimePart ? mimePart.FileName : part.ContentDisposition?.FileName ?? part.ContentType.Name, null);

    private static (string Text, string Html) Bodies(TextPart? plain, TextPart? html, InboundMailLimits limits)
    {
        var plainText = InboundText.Clean(TextOf(plain), singleLine: false);
        var htmlText = InboundText.Clean(TextOf(html), singleLine: false);

        // HTML over the limit is not stored: a cut HTML is no HTML. The text is still made of the part of it that fits.
        var htmlTooLong = htmlText.Length > limits.MaxHtmlChars;
        var storedHtml = htmlTooLong ? string.Empty : htmlText;

        var text = plainText;
        var textCut = false;
        if (string.IsNullOrWhiteSpace(plainText) && htmlText.Length > 0)
        {
            (text, textCut) = HtmlToPlainText(InboundText.Truncate(htmlText, limits.MaxHtmlChars), limits);
            textCut |= htmlTooLong;
            text = InboundText.Clean(text, singleLine: false);
        }

        if (text.Length > limits.MaxTextChars || textCut)
        {
            text = InboundText.Truncate(text, limits.MaxTextChars) + TruncationNote;
        }

        return (text, storedHtml);
    }

    // The converter stops at its limits with a FormatException; what it wrote until then is the text, and it is reported as cut.
    private static (string Text, bool Cut) HtmlToPlainText(string html, InboundMailLimits limits)
    {
        var converter = new HtmlToText
        {
            MaxInputLength = Math.Max(html.Length, 1),
            MaxOutputLength = limits.MaxTextChars + 1_000,
        };
        using var writer = new StringWriter();
        try
        {
            converter.Convert(new StringReader(html), writer);
            return (writer.ToString(), false);
        }
        catch (FormatException)
        {
            return (writer.ToString(), true);
        }
    }

    private static string? TextOf(TextPart? part)
    {
        if (part is null)
        {
            return null;
        }

        try
        {
            return part.Text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A charset or a transfer encoding nobody can read: the part counts as empty, the raw message is still there.
            return null;
        }
    }

    private static List<ParsedInboundAttachment> Attachments(IReadOnlyList<MimeEntity> leaves, TextPart? plain, TextPart? html)
    {
        var attachments = new List<ParsedInboundAttachment>();
        for (var index = 0; index < leaves.Count; index++)
        {
            var leaf = leaves[index];
            if (ReferenceEquals(leaf, plain) || ReferenceEquals(leaf, html))
            {
                continue;
            }

            var mimeType = InboundText.Truncate(leaf.ContentType.MimeType.ToLowerInvariant(), MaxContentTypeChars);
            var contentId = InboundText.Truncate(InboundText.Clean(leaf.ContentId, singleLine: true), MaxContentIdChars);
            attachments.Add(new ParsedInboundAttachment(
                index,
                InboundFileNames.Sanitize(NameOf(leaf), attachments.Count + 1, mimeType),
                mimeType,
                Safe(() => InboundMimeParts.DecodedSize(leaf), 0L),
                contentId.Length == 0 ? null : contentId,
                IsInline: contentId.Length > 0 && !leaf.IsAttachment));
        }

        return attachments;
    }

    private static string Addresses(InternetAddressList? list)
    {
        if (list is null)
        {
            return string.Empty;
        }

        var joined = new StringBuilder();
        foreach (var address in list)
        {
            var text = InboundText.Clean(Safe<string?>(() => address.ToString(false), null), singleLine: true);
            if (text.Length == 0)
            {
                continue;
            }

            if (joined.Length + text.Length + 2 > MaxAddressListChars)
            {
                break;
            }

            if (joined.Length > 0)
            {
                joined.Append(", ");
            }

            joined.Append(text);
        }

        return joined.ToString();
    }

    // The last identifiers that fit: the oldest of a long chain are the ones to go.
    private static string JoinReferences(IReadOnlyList<string> ids)
    {
        var kept = new List<string>(ids);
        while (kept.Count > 1 && kept.Sum(id => id.Length + 1) > MaxReferencesChars)
        {
            kept.RemoveAt(0);
        }

        return string.Join(' ', kept);
    }

    private static string? Header(MimeMessage message, HeaderId id) => Header(() => message.Headers[id]);

    private static string? Header(MimeMessage message, string name) => Header(() => message.Headers[name]);

    private static string? Header(Func<string?> read)
    {
        var value = InboundText.Clean(Safe(read, null), singleLine: true);
        return value.Length == 0 ? null : value;
    }

    // MimeKit 5 is strict in its setters and mostly forgiving in its getters, but "mostly" is not a promise to rely on for text
    // that comes from the internet: a getter that throws must not be what loses a message.
    private static T Safe<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return fallback;
        }
    }
}
