using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tabormat.Shared;

/// <summary>
/// Template of the number of an invoice to a parent (D-054): any text with the tokens <c>{RRRR}</c> / <c>{RR}</c> (year of
/// the issue date), <c>{N}</c> to <c>{NNNNNN}</c> (sequence padded with zeros to the token's width, never cut off) and
/// <c>{AKCE}</c> (the event code of the camp). The server validates and renders numbers with it, the frontend shows the
/// same rules and a live preview, so both use this one class.
/// </summary>
public sealed partial class InvoiceNumberTemplate
{
    /// <summary>Template of a new organizer: purely numeric, e.g. 20260001.</summary>
    public const string Default = "{RRRR}{NNNN}";

    /// <summary>
    /// Template a camp's own series starts from: the event code tells its numbers apart from the organizer's series, so a
    /// new own series starts at 1 (e.g. LT-2026-001).
    /// </summary>
    public const string DefaultCamp = "{AKCE}-{RRRR}-{NNN}";

    /// <summary>Longest template (columns <c>Organizers.InvoiceNumberTemplate</c>, <c>Camps.InvoiceNumberTemplate</c>).</summary>
    public const int MaxLength = 50;

    /// <summary>Longest invoice number (column <c>Invoices.InvoiceNumber</c>).</summary>
    public const int MaxNumberLength = 100;

    /// <summary>Longest event code (column <c>Camps.InvoiceEventCode</c>).</summary>
    public const int MaxEventCodeLength = 20;

    /// <summary>Highest sequence (next number) an organizer can set.</summary>
    public const int MaxSequence = 99_999_999;

    public const string YearToken = "{RRRR}";
    public const string ShortYearToken = "{RR}";
    public const string EventCodeToken = "{AKCE}";

    public const string EventCodeMissingError =
        "Šablona čísla faktury obsahuje {AKCE}, ale akce nemá zkratku. Doplňte ji v Číslování faktur akce (záložka Faktury).";

    /// <summary>Saving a camp's numbering whose template uses <c>{AKCE}</c> without a code (server 400, dialog's field).</summary>
    public const string EventCodeRequiredError = "Šablona čísel faktur této akce obsahuje {AKCE}: vyplňte zkratku akce.";

    private const string AllowedTextDescription = "písmena bez diakritiky, číslice, pomlčku, podtržítko a tečku";

    private enum Kind { Text, Year, ShortYear, Sequence, EventCode }

    private sealed record Segment(Kind Kind, string Text = "", int Width = 0);

    private readonly IReadOnlyList<Segment> _segments;

    private InvoiceNumberTemplate(string text, IReadOnlyList<Segment> segments)
    {
        Text = text;
        _segments = segments;
        HasYear = segments.Any(s => s.Kind is Kind.Year or Kind.ShortYear);
        UsesEventCode = segments.Any(s => s.Kind == Kind.EventCode);
        SequenceWidth = segments.Single(s => s.Kind == Kind.Sequence).Width;
    }

    /// <summary>The template as the organizer entered it (trimmed).</summary>
    public string Text { get; }

    /// <summary>Contains <c>{RRRR}</c> or <c>{RR}</c>: the sequence starts again from 1 every year (D-054 bod 4).</summary>
    public bool HasYear { get; }

    /// <summary>Contains <c>{AKCE}</c>: a number can be rendered only for a camp with an event code.</summary>
    public bool UsesEventCode { get; }

    /// <summary>Minimal width of the sequence (number of N in the token).</summary>
    public int SequenceWidth { get; }

    /// <summary>Parses a template; on failure the error is a Czech message for the organizer.</summary>
    public static bool TryParse(string? text, out InvoiceNumberTemplate template, out string error)
    {
        template = null!;
        error = string.Empty;
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            error = "Zadejte šablonu čísla faktury.";
            return false;
        }

        if (trimmed.Length > MaxLength)
        {
            error = $"Šablona čísla faktury smí mít nejvýše {MaxLength} znaků.";
            return false;
        }

        var segments = new List<Segment>();
        var literal = new StringBuilder();
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (c == '{')
            {
                var end = trimmed.IndexOf('}', i);
                var next = trimmed.IndexOf('{', i + 1);
                if (end < 0 || (next >= 0 && next < end))
                {
                    error = "Složená závorka v šabloně patří jen ke značce, například {RRRR}.";
                    return false;
                }

                var token = trimmed[i..(end + 1)];
                var segment = ParseToken(token);
                if (segment is null)
                {
                    error = $"Neznámá značka {token}. Šablona zná {YearToken}, {ShortYearToken}, {{N}} až {{NNNNNN}} a {EventCodeToken}.";
                    return false;
                }

                if (literal.Length > 0)
                {
                    segments.Add(new Segment(Kind.Text, literal.ToString()));
                    literal.Clear();
                }

                segments.Add(segment);
                i = end;
                continue;
            }

            if (c == '}')
            {
                error = "Složená závorka v šabloně patří jen ke značce, například {RRRR}.";
                return false;
            }

            if (!IsAllowedTextChar(c))
            {
                error = $"Znak „{c}“ v čísle faktury nejde použít. Mimo značky smí šablona obsahovat jen {AllowedTextDescription}.";
                return false;
            }

            literal.Append(c);
        }

        if (literal.Length > 0)
        {
            segments.Add(new Segment(Kind.Text, literal.ToString()));
        }

        var sequences = segments.Count(s => s.Kind == Kind.Sequence);
        if (sequences == 0)
        {
            error = "Šablona musí obsahovat pořadové číslo: značku {N} až {NNNNNN}.";
            return false;
        }

        if (sequences > 1)
        {
            error = "Pořadové číslo ({N} až {NNNNNN}) smí být v šabloně jen jednou.";
            return false;
        }

        if (LongestNumber(segments) > MaxNumberLength)
        {
            error = $"Číslo faktury podle této šablony by mohlo mít víc než {MaxNumberLength} znaků. Zkraťte text nebo ubírejte značky {EventCodeToken}.";
            return false;
        }

        template = new InvoiceNumberTemplate(trimmed, segments);
        return true;
    }

    /// <summary>The template or a Czech error (see <see cref="TryParse"/>).</summary>
    public static string? Validate(string? text) => TryParse(text, out _, out var error) ? null : error;

    /// <summary>A valid template (throws on an invalid one: stored templates were validated when saved).</summary>
    public static InvoiceNumberTemplate Parse(string? text) =>
        TryParse(text, out var template, out var error) ? template : throw new FormatException(error);

    /// <summary>Validates an optional event code (<c>{AKCE}</c>); null when it is fine (an empty code is fine).</summary>
    public static string? ValidateEventCode(string? code)
    {
        var trimmed = code?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return null;
        }

        return trimmed.Length <= MaxEventCodeLength && trimmed.All(IsAllowedEventCodeChar)
            ? null
            : $"Zkratka akce smí mít nejvýše {MaxEventCodeLength} znaků: písmena bez diakritiky, číslice, pomlčku a podtržítko.";
    }

    /// <summary>An event code as stored: trimmed, null when empty.</summary>
    public static string? NormalizeEventCode(string? code) => string.IsNullOrWhiteSpace(code) ? null : code.Trim();

    /// <summary>
    /// The number for the year of the issue date and the sequence; false with a Czech error when the template needs an
    /// event code the camp does not have.
    /// </summary>
    public bool TryRender(int year, int sequence, string? eventCode, out string number, out string error)
    {
        number = string.Empty;
        error = string.Empty;
        if (UsesEventCode && string.IsNullOrWhiteSpace(eventCode))
        {
            error = EventCodeMissingError;
            return false;
        }

        var builder = new StringBuilder();
        foreach (var segment in _segments)
        {
            builder.Append(segment.Kind switch
            {
                Kind.Text => segment.Text,
                Kind.Year => (year % 10_000).ToString("D4", CultureInfo.InvariantCulture),
                Kind.ShortYear => (year % 100).ToString("D2", CultureInfo.InvariantCulture),
                Kind.Sequence => sequence.ToString("D" + segment.Width.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
                _ => eventCode!.Trim(),
            });
        }

        number = builder.ToString();
        return true;
    }

    /// <summary>The number (see <see cref="TryRender"/>); throws when the event code is missing.</summary>
    public string Render(int year, int sequence, string? eventCode = null) =>
        TryRender(year, sequence, eventCode, out var number, out var error) ? number : throw new InvalidOperationException(error);

    /// <summary>
    /// The sequence of a number of this template and year, or null when the number has another shape. With no event code,
    /// <c>{AKCE}</c> matches any code (the organizer's series shared by camps with different codes).
    /// </summary>
    public int? SequenceOf(string? invoiceNumber, int year, string? eventCode = null)
    {
        if (string.IsNullOrEmpty(invoiceNumber))
        {
            return null;
        }

        var pattern = new StringBuilder("^");
        foreach (var segment in _segments)
        {
            pattern.Append(segment.Kind switch
            {
                Kind.Text => Regex.Escape(segment.Text),
                Kind.Year => (year % 10_000).ToString("D4", CultureInfo.InvariantCulture),
                Kind.ShortYear => (year % 100).ToString("D2", CultureInfo.InvariantCulture),
                Kind.Sequence => "(?<n>\\d{" + segment.Width.ToString(CultureInfo.InvariantCulture) + ",9})",
                _ => string.IsNullOrWhiteSpace(eventCode)
                    ? "[A-Za-z0-9_-]{1," + MaxEventCodeLength.ToString(CultureInfo.InvariantCulture) + "}"
                    : Regex.Escape(eventCode.Trim()),
            });
        }

        pattern.Append('$');
        var match = Regex.Match(invoiceNumber, pattern.ToString(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return match.Success && int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var sequence)
            ? sequence
            : null;
    }

    /// <summary>
    /// Variable symbol of an invoice with this number (D-054 bod 5): its digits when there are 1 to 10 of them, otherwise
    /// null (the VS is then generated as YY + 8 digits).
    /// </summary>
    public static string? VariableSymbolOf(string? invoiceNumber)
    {
        var digits = new string((invoiceNumber ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return digits.Length is >= 1 and <= 10 ? digits : null;
    }

    public override string ToString() => Text;

    private static Segment? ParseToken(string token) => token switch
    {
        YearToken => new Segment(Kind.Year),
        ShortYearToken => new Segment(Kind.ShortYear),
        EventCodeToken => new Segment(Kind.EventCode),
        _ when SequenceToken().IsMatch(token) => new Segment(Kind.Sequence, Width: token.Length - 2),
        _ => null,
    };

    private static int LongestNumber(IEnumerable<Segment> segments) =>
        segments.Sum(s => s.Kind switch
        {
            Kind.Text => s.Text.Length,
            Kind.Year => 4,
            Kind.ShortYear => 2,
            Kind.Sequence => Math.Max(s.Width, 9),
            _ => MaxEventCodeLength,
        });

    private static bool IsAllowedTextChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.';

    private static bool IsAllowedEventCodeChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    [GeneratedRegex("^\\{N{1,6}\\}$", RegexOptions.CultureInvariant)]
    private static partial Regex SequenceToken();
}
