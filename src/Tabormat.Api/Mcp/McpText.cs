using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Tabormat.Shared;

namespace Tabormat.Api.Mcp;

/// <summary>
/// What every string of a successful tool result goes through on its way out (D-114): invisible characters are removed and a Czech birth number typed into free text is
/// masked. It is one function in the one place the results are serialized (<see cref="McpCleanStringConverter"/>, used by <see cref="McpToolResult.Ok{T}"/>), so no tool
/// has to remember it and a tool of a later package gets it without a line of code. When the owner of the instance gave the AI applications access to every value
/// (<see cref="McpDataAccess"/>), only the invisible characters go and a birth number stays as it was typed (<see cref="McpVisibleStringConverter"/>).
/// <para>
/// <b>Invisible characters</b> are the Unicode category Cf: zero-width characters (U+200B to U+200F, U+2060), the bidirectional controls (U+202A to U+202E, U+2066 to
/// U+2069), the byte order mark, the soft hyphen and the tag characters (U+E0000 to U+E007F, the carrier of the "ASCII smuggling" trick). A person sees nothing of them and
/// a model reads them: they hide an instruction in a name or a mail. They are removed, which also splits an emoji joined with U+200D into its parts (accepted).
/// The invisible marks of other categories (a variation selector, the combining grapheme joiner, a filler, a control character) belong to writing and emoji and stay,
/// only not between the digits of a number, which they would hide from the mask.
/// </para>
/// <para>
/// <b>Birth numbers.</b> A parent writes "additional information about the child" into free fields and puts the birth number or the health state into them, so the text
/// of a tool carries one only with that access. The rules are those of <see cref="BirthNumber"/> (the date part with the offsets +20, +50 and +70 in the month, 9 digits only before
/// 1954, a 10-digit number divisible by 11): <c>YYMMDD/SSSS</c> with a slash is masked when it has a date and the shape of a number, a day the month does not have
/// included (a mistyped number is still a number), the checksum not asked for; the same without a slash only when it is 10 digits and the checksum holds, because
/// ten digits are otherwise just ten digits. The digits may be of any script. A text cut by an ellipsis (the preview of a message) can end inside a number, which then
/// has neither its length nor its checksum: a date and one to three more digits right before the ellipsis are masked too, a phone number that looks so included (the whole
/// text has it). Limits, so that nobody expects more: a nine-digit number without a slash (a phone number looks the same) and a birth number
/// written in words, with other separators or split in two messages are not recognized; <c>NNNNNN/NNNN</c> with a valid date that is really a bank account
/// (a six-digit account number and a four-digit bank code) is masked too; an account <c>123456789/0800</c>, <c>19-2000145399/0800</c>, a variable symbol and a phone
/// number are not (their digits do not form a date, or they are followed by a bank code, or they have nine digits). Identifiers that are strings (invoice number, link,
/// cursor) are exempt with <see cref="McpVerbatimStringConverter"/>: a mask in them would break them.
/// </para>
/// </summary>
public static partial class McpText
{
    public const string BirthNumberMask = "[rodné číslo skryto]";

    /// <summary>The text without invisible characters and without birth numbers, the one a preview was cut in included.</summary>
    public static string Clean(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : MaskCutBirthNumber(MaskBirthNumbers(InvisibleInNumber().Replace(StripInvisible(text), string.Empty)));

    /// <summary>The text without the characters of the Unicode category Cf (surrogate pairs are judged as one character, so the tag characters go).</summary>
    public static string StripInvisible(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var any = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format)
            {
                any = true;
                break;
            }
        }

        if (!any)
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format)
            {
                builder.Append(rune.ToString());
            }
        }

        return builder.ToString();
    }

    /// <summary>The text with every birth number replaced by <see cref="BirthNumberMask"/> (see the limits in the description of the class).</summary>
    public static string MaskBirthNumbers(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length < 9)
        {
            return text ?? string.Empty;
        }

        return Candidate().Replace(text, match =>
        {
            var date = AsciiDigits(match.Groups["d"].Value);
            var serial = AsciiDigits(match.Groups["s"].Value);
            var separator = match.Groups["sep"].Value;
            var followedByBankCode = match.Groups["bank"].Success;
            if (separator.Contains('/'))
            {
                return IsBirthNumber(date, serial, requireChecksum: false) ? BirthNumberMask : match.Value;
            }

            // No slash: the number has to be the ten digits of a birth number from 1954 and divisible by 11, and not be an account number in front of a bank code.
            return serial.Length == 4 && !followedByBankCode && IsBirthNumber(date, serial, requireChecksum: true) ? BirthNumberMask : match.Value;
        });
    }

    /// <summary>Whether <paramref name="text"/> holds a birth number by the same rules as <see cref="MaskBirthNumbers"/> (the check of the input of a tool, D-120 R6).</summary>
    public static bool ContainsBirthNumber(string? text) => !string.Equals(MaskBirthNumbers(text), text ?? string.Empty, StringComparison.Ordinal);

    // The rest of the number is not known: either length may be meant (nine digits before 1954, or ten) and only the date can be judged.
    private static string MaskCutBirthNumber(string text) => CutCandidate().Replace(text, match =>
    {
        var date = AsciiDigits(match.Groups["d"].Value);
        return (BirthNumber.DateOfBirth(date + "000") ?? BirthNumber.DateOfBirth(date + "0000")) is null ? match.Value : BirthNumberMask;
    });

    // \d takes the digits of every script, the rules of the number only read 0 to 9.
    private static string AsciiDigits(string digits) => string.Create(digits.Length, digits, static (span, source) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            span[i] = (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(source[i]));
        }
    });

    private static bool IsBirthNumber(string date, string serial, bool requireChecksum)
    {
        var problem = BirthNumber.Check(date + "/" + serial);
        return requireChecksum
            ? problem == BirthNumberProblem.None
            : problem is BirthNumberProblem.None or BirthNumberProblem.Day or BirthNumberProblem.Checksum;
    }

    // Six digits, a separator (a slash with spaces around it allowed, a single space or nothing) and three or four digits; not part of a longer run of digits and, for the
    // form without a slash, not followed by "/dddd" (an account number in front of its bank code).
    [GeneratedRegex(@"(?<!\d)(?<d>\d{6})(?<sep>\s?/\s?|\s?)(?<s>\d{3,4})(?!\d)(?<bank>(?=/\d{4}(?!\d)))?", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Candidate();

    // The same start of a number, at most three digits of its second part and the ellipsis that ends the text.
    [GeneratedRegex(@"(?<!\d)(?<d>\d{6})(?:\s?/\s?|\s?)\d{1,3}(?=\s?…\z)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CutCandidate();

    // What a person does not see and is not of the category Cf, between digits (U+E0100 to U+E01EF are written as their surrogate pairs).
    [GeneratedRegex(@"(?<=[\d/\s])(?:[\u0000-\u0008\u000E-\u001F\u007F-\u0084\u0086-\u009F\u034F\u115F\u1160\u17B4\u17B5\u180B-\u180F\u3164\uFE00-\uFE0F\uFFA0]|\uDB40[\uDD00-\uDDEF])+(?=[\d/\s])",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex InvisibleInNumber();
}

/// <summary>
/// The converter every string of a tool result is written with (<see cref="McpText.Clean"/>). Registered once in the options of <see cref="McpToolResult"/>; it is
/// not consulted for ids, dates, numbers and enum values, which are other types.
/// </summary>
public sealed class McpCleanStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString();

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(McpText.Clean(value));
}

/// <summary>
/// The converter of the strings of a result that returns every value (<see cref="McpToolResult.SensitiveOptions"/>): birth numbers stay as they are, only the invisible characters go.
/// </summary>
public sealed class McpVisibleStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString();

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(McpText.StripInvisible(value));
}

/// <summary>
/// Marks a string property of an output type that is an identifier and not text (an invoice number, a bank account, the address of a link, a cursor, a code): it is
/// written as it is, without the cleaning of <see cref="McpCleanStringConverter"/>, which could mask a part of it that looks like a birth number. Put on a record
/// parameter as <c>[property: McpVerbatim]</c>; <see cref="McpToolResult.Options"/> reads it. Deliberately not a <c>[JsonConverter]</c> on the property: that would
/// turn the property of the output schema of the tool into "anything". The test of the output types pins the list of these properties.
/// <para>
/// On an <b>argument</b> of a tool that writes (a parameter, or a property of an object it takes) the same mark means the string is data and not content, and the guard of the
/// input (<see cref="McpInputGuard"/>) does not judge it: a search text, an e-mail address that is a field of the form (the second guardian). Nothing that a parent or a
/// recipient reads as text may carry it.
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class McpVerbatimAttribute : Attribute;

/// <summary>The converter of the properties marked <see cref="McpVerbatimAttribute"/>: the string as it is.</summary>
public sealed class McpVerbatimStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString();

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}
