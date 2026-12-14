using System.Text.RegularExpressions;

namespace Tabormat.Shared;

public enum PhoneNumberProblem
{
    None,

    /// <summary>Something else than digits, spaces, dashes and a leading „+“.</summary>
    InvalidCharacters,

    /// <summary>Fewer than 9 digits (a Czech number without the prefix).</summary>
    TooShort,

    /// <summary>More than 15 digits (ITU-T E.164).</summary>
    TooLong,

    /// <summary>A number without „+“ that is not a 9-digit Czech number.</summary>
    LocalNumberNotNineDigits
}

/// <summary>
/// The rules of a guardian's e-mail and phone in one place: the server validator (<c>ContactValidator</c>) and the
/// application wizard both read them, so the form never accepts what the API rejects (audit A4: the wizard checked the
/// e-mail with <c>MailAddress</c> and let „a@b“ through, the API wants a top-level domain). Each side maps a problem to
/// its own message. The values are checked as given: the wizard trims them first, the API does not.
/// </summary>
public static class ContactRules
{
    // Simplified RFC 5322 email regex
    private static readonly Regex EmailRegex = new(
        @"^[a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*\.[a-zA-Z]{2,}$",
        RegexOptions.Compiled);

    /// <summary>Whether the e-mail has the shape the API accepts: ASCII, one „@“ and a domain ending with a 2+ letter TLD.</summary>
    public static bool IsValidEmail(string email) => EmailRegex.IsMatch(email);

    /// <summary>
    /// The first problem of a phone number, or <see cref="PhoneNumberProblem.None"/>. Spaces and dashes separate the
    /// digits; a leading „+“ starts an international number (9–15 digits), without it the number must have 9 digits.
    /// </summary>
    public static PhoneNumberProblem CheckPhone(string phone)
    {
        // Strip all spaces and dashes for digit count validation
        var digitsOnly = phone.Replace(" ", "").Replace("-", "");
        if (digitsOnly.StartsWith("+"))
        {
            digitsOnly = digitsOnly.Substring(1);
        }

        // Must be all digits after stripping + prefix
        if (!digitsOnly.All(char.IsDigit))
        {
            return PhoneNumberProblem.InvalidCharacters;
        }

        // Check digit count: minimum 9 digits (Czech without prefix), max 15 (ITU-T E.164)
        if (digitsOnly.Length < 9)
        {
            return PhoneNumberProblem.TooShort;
        }

        if (digitsOnly.Length > 15)
        {
            return PhoneNumberProblem.TooLong;
        }

        // With +, the digit count above is the whole check; without it, only a Czech number (9 digits) is unambiguous
        if (phone.StartsWith("+") || digitsOnly.Length == 9)
        {
            return PhoneNumberProblem.None;
        }

        return PhoneNumberProblem.LocalNumberNotNineDigits;
    }
}
