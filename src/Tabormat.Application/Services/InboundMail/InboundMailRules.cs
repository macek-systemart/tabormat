namespace Tabormat.Application.Services.InboundMail;

/// <summary>What the rules of the platform decide about a received message before anything is spent on it (D-096).</summary>
/// <param name="Drop">The message is thrown away (status <c>Dropped</c>, raw file deleted): it is our own mail coming back.</param>
/// <param name="DropReason">Why, for the log; null unless <paramref name="Drop"/>.</param>
/// <param name="IsAutomatic">
/// The message was written by a machine (a bounce, a delivery report, an out-of-office reply, a mailing). It is shown in the mailbox
/// but E3 never sends a notification about it: an automatic message answered by an automatic message is how mail loops start.
/// </param>
public sealed record InboundMailVerdict(bool Drop, string? DropReason, bool IsAutomatic);

/// <summary>
/// The loop guard and the detection of automatic messages (D-096). The platform sends notifications about the mailbox to the
/// contact e-mail of the organizer, which may be an address of the mailbox the platform downloads from; without a guard such a notification
/// arrives in the mailbox, causes a notification, and so on. Only the headers of the message itself count, not those of a part or of an attached
/// message (a forwarded notification is a mail like any other).
/// </summary>
public static class InboundMailRules
{
    /// <summary>Set by the platform on its notifications about a mailbox (E3).</summary>
    public const string NotificationHeader = "X-Tabormat-Notification";

    /// <summary>Set by the platform on any mail that must not be answered or notified about again.</summary>
    public const string LoopHeader = "X-Tabormat-Loop";

    /// <param name="mail">The parsed message.</param>
    /// <param name="systemDomains">The domains of the system mail of the instance (<c>MailProcessing:SystemDomains</c>), subdomains included.</param>
    /// <param name="ownSenderAddress">
    /// The sender address of the own SMTP server of the organizer whose mailbox it is, compared as a whole address: the domain of such an address is
    /// usually a public one (a mailbox at a provider), so a domain would take in every automatic message of every sender there.
    /// </param>
    public static InboundMailVerdict Evaluate(ParsedInboundMail mail, IReadOnlyCollection<string> systemDomains, string? ownSenderAddress)
    {
        ArgumentNullException.ThrowIfNull(mail);

        if (mail.HasLoopHeader)
        {
            return new InboundMailVerdict(true, "LoopHeader", true);
        }

        var autoSubmitted = IsAutoSubmitted(mail.AutoSubmitted);
        if (autoSubmitted && (IsSystemDomain(DomainOf(mail.FromAddress), systemDomains) || IsOwnAddress(mail.FromAddress, ownSenderAddress)))
        {
            return new InboundMailVerdict(true, "OwnAutoSubmitted", true);
        }

        var automatic = autoSubmitted
            || IsBulkPrecedence(mail.Precedence)
            || mail.IsReport;
        return new InboundMailVerdict(false, null, automatic);
    }

    // RFC 3834: the value is "no" for a message written by a person, otherwise auto-generated, auto-replied or auto-notified, then
    // maybe parameters after a semicolon. A present header with another value is automatic.
    private static bool IsAutoSubmitted(string? value)
    {
        var keyword = value?.Split(';')[0].Trim();
        return !string.IsNullOrEmpty(keyword) && !keyword.Equals("no", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBulkPrecedence(string? value) =>
        value?.Trim() is { } keyword
        && (keyword.Equals("bulk", StringComparison.OrdinalIgnoreCase)
            || keyword.Equals("list", StringComparison.OrdinalIgnoreCase)
            || keyword.Equals("junk", StringComparison.OrdinalIgnoreCase));

    // The domain of an address; null when there is none.
    private static string? DomainOf(string? address)
    {
        var at = address?.LastIndexOf('@') ?? -1;
        return at >= 0 && at < address!.Length - 1 ? address[(at + 1)..].Trim('>', ' ').TrimEnd('.').ToLowerInvariant() : null;
    }

    // The domain itself or any subdomain of it: the bounce domain of the sender service (bounce.…) is ours as well.
    private static bool IsSystemDomain(string? domain, IReadOnlyCollection<string> systemDomains) =>
        domain is not null
        && systemDomains.Any(own => domain.Equals(own, StringComparison.Ordinal) || domain.EndsWith("." + own, StringComparison.Ordinal));

    private static bool IsOwnAddress(string? address, string? ownSenderAddress) =>
        !string.IsNullOrWhiteSpace(address) && !string.IsNullOrWhiteSpace(ownSenderAddress)
        && address.Trim().Equals(ownSenderAddress.Trim(), StringComparison.OrdinalIgnoreCase);
}
