using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Tabormat.Application.Services;

/// <summary>
/// Organizer contact e-mail: exactly one plain mailbox address ("info@tabor.cz"). The e-mail worker uses it as the
/// Reply-To and recipient address (MimeKit <c>MailboxAddress</c>), and silently drops a Reply-To it cannot parse, so the
/// check is deliberately stricter than MimeKit: ASCII dot-atom local part, a domain of LDH labels with at least one dot,
/// no display name, comments, quotes, brackets, whitespace or control characters, and a System.Net.Mail round-trip.
/// </summary>
public static partial class ContactEmailAddress
{
    public const string InvalidMessage = "Kontaktní e-mail musí být jedna platná e-mailová adresa, například info@tabor.cz.";

    /// <summary>RFC 5321 limit of a forward path.</summary>
    private const int MaxLength = 254;

    public static bool IsValid(string? value) =>
        value is { Length: > 0 and <= MaxLength }
        && Mailbox().IsMatch(value)
        && MailAddress.TryCreate(value, out var parsed)
        && parsed.Address == value
        && parsed.DisplayName.Length == 0;

    // \z, not $: "$" would also match before a trailing line feed.
    [GeneratedRegex(
        @"^[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+(?:\.[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+)*" +
        @"@(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Mailbox();
}
