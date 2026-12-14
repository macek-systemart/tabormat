using System.Text.RegularExpressions;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// The identifiers of the headers <c>Message-ID</c>, <c>In-Reply-To</c> and <c>References</c> of a received message (D-096). They
/// are stored and compared without the angle brackets. A value that is not <c>left@right</c> of the printable characters RFC 5322
/// allows (no space, no line break) is not an identifier: MimeKit 5 takes almost anything for a <c>MessageId</c>
/// (<c>not a valid id</c> comes back as <c>notavalidid</c>), and what we send back in <c>In-Reply-To</c> must be one the sender of
/// the mail accepts.
/// </summary>
public static partial class InboundMessageIds
{
    /// <summary>The longest identifier that is kept (<c>InboundEmailConfiguration.MessageIdMaxLength</c>; the pattern allows at most 457).</summary>
    public const int MaxLength = 512;

    /// <summary>
    /// The same pattern as <c>SmtpEmailSender.TryNormalizeMessageId</c> of the e-mail service, which has the same job for the
    /// identifiers it sends in <c>In-Reply-To</c> (the two projects share no code, so the contract is the pattern).
    /// </summary>
    [GeneratedRegex(
        @"^[A-Za-z0-9!#$%&'*+/=?^_`{|}~.\-]{1,200}@[A-Za-z0-9!#$%&'*+/=?^_`{|}~.\-\[\]:]{1,255}\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"<([^<>\s]+)>", RegexOptions.CultureInvariant)]
    private static partial Regex Bracketed();

    /// <summary>The identifier without brackets, or false when <paramref name="value"/> is not one.</summary>
    public static bool TryNormalize(string? value, out string id)
    {
        id = value?.Trim().Trim('<', '>') ?? string.Empty;
        if (id.Length <= MaxLength && IdPattern().IsMatch(id))
        {
            return true;
        }

        id = string.Empty;
        return false;
    }

    /// <summary>
    /// Every identifier of a header that lists them (<c>&lt;a@x&gt; &lt;b@y&gt;</c>), in order and without duplicates; text that is
    /// no identifier is skipped. A value without brackets (<c>a@x</c>, which some senders write) is read as a list of words.
    /// </summary>
    public static IReadOnlyList<string> ExtractAll(string? headerValue)
    {
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return [];
        }

        var candidates = Bracketed().Matches(headerValue).Select(match => match.Groups[1].Value).ToList();
        if (candidates.Count == 0)
        {
            candidates = [.. headerValue.Split([' ', '\t', ',', ';'], StringSplitOptions.RemoveEmptyEntries)];
        }

        var ids = new List<string>();
        foreach (var candidate in candidates)
        {
            if (TryNormalize(candidate, out var id) && !ids.Contains(id, StringComparer.Ordinal))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <summary>
    /// The identifier of an e-mail sent by the platform: its <c>Message-Id</c> is <c>{EmailMessage.MessageId:N}@{domain}</c>
    /// (D-090, <c>SmtpEmailSender</c>), and that GUID is <c>ApplicationEmailLog.EmailMessageId</c>. Null for any other identifier.
    /// </summary>
    public static Guid? SentMessageGuid(string id)
    {
        var at = id.IndexOf('@', StringComparison.Ordinal);
        return at == 32 && Guid.TryParseExact(id.AsSpan(0, 32), "N", out var guid) ? guid : null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._=+\-]{1,128}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProviderIdPattern();

    /// <summary>
    /// The identifier an e-mail sent through Amazon SES carries in the platform's records. SES replaces our <c>Message-ID</c> with its own,
    /// <c>{id}@{region}.amazonses.com</c>, and gives the same <c>{id}</c> back in the answer to the end of the message
    /// (<c>ApplicationEmailLog.ProviderMessageId</c>, D-095, D-097), so a reply to such an e-mail names the application only by it. Null for any other
    /// identifier: the stored value never contains an <c>@</c>, so a whole identifier is never one (D-100).
    /// </summary>
    public static string? ProviderMessageId(string id)
    {
        var at = id.LastIndexOf('@');
        if (at <= 0)
        {
            return null;
        }

        var domain = id[(at + 1)..].Trim().TrimEnd('.');
        var local = id[..at];
        var isSes = domain.Equals("amazonses.com", StringComparison.OrdinalIgnoreCase)
                    || domain.EndsWith(".amazonses.com", StringComparison.OrdinalIgnoreCase);
        return isSes && ProviderIdPattern().IsMatch(local) ? local : null;
    }
}
