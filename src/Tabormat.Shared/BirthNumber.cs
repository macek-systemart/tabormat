using System.Text.RegularExpressions;

namespace Tabormat.Shared;

public enum BirthNumberProblem
{
    None,

    /// <summary>Not „YYMMDD/XXX(X)“ (the slash is optional).</summary>
    Format,

    /// <summary>The month part is no month (even with the +50 / +20 / +70 offsets).</summary>
    Month,

    /// <summary>The day does not exist in that month and year (0, 32, but also 31. 2. or 29. 2. 2015).</summary>
    Day,

    /// <summary>A 10-digit number (from 1954) is not divisible by 11.</summary>
    Checksum
}

/// <summary>
/// The rules of a Czech birth number (zákon 133/2000 Sb., § 13) in one place: the server validator
/// (<c>BirthNumberValidator</c>) and the application wizard both read them, so the form never accepts what the API
/// rejects or the other way round (audit P7: 31. 2. passed on both sides because each only checked day ≤ 31).
/// </summary>
public static class BirthNumber
{
    // [0-9], not \d: that takes the digits of every script, which int.Parse does not read.
    private static readonly Regex Pattern = new("^([0-9]{6})/?([0-9]{3,4})$", RegexOptions.Compiled);

    /// <summary>Whether the text has the shape of a birth number, so that <see cref="Check"/> can say more.</summary>
    public static bool HasBirthNumberShape(string birthNumber) => Pattern.IsMatch(birthNumber);

    /// <summary>
    /// The first problem of an already trimmed birth number (the form removes spaces first), or
    /// <see cref="BirthNumberProblem.None"/>. The order is format, month, day, checksum.
    /// </summary>
    public static BirthNumberProblem Check(string birthNumber)
    {
        var match = Pattern.Match(birthNumber);
        if (!match.Success)
        {
            return BirthNumberProblem.Format;
        }

        var datePart = match.Groups[1].Value;
        var suffixPart = match.Groups[2].Value;
        var isPost1954 = suffixPart.Length == 4;
        var year = FullYear(int.Parse(datePart[..2]), isPost1954);

        var month = DecodeMonth(int.Parse(datePart.AsSpan(2, 2)), year);
        if (month is null)
        {
            return BirthNumberProblem.Month;
        }

        var day = int.Parse(datePart.AsSpan(4, 2));
        if (day < 1 || day > DateTime.DaysInMonth(year, month.Value))
        {
            return BirthNumberProblem.Day;
        }

        // Checksum of the 10-digit numbers (from 1954)
        if (isPost1954 && long.Parse(datePart + suffixPart) % 11 != 0)
        {
            return BirthNumberProblem.Checksum;
        }

        return BirthNumberProblem.None;
    }

    /// <summary>The date of birth encoded in the number, or null when the format, month or day is wrong (the checksum is not looked at).</summary>
    public static DateOnly? DateOfBirth(string birthNumber)
    {
        var match = Pattern.Match(birthNumber);
        if (!match.Success)
        {
            return null;
        }

        var datePart = match.Groups[1].Value;
        var year = FullYear(int.Parse(datePart[..2]), match.Groups[2].Value.Length == 4);
        var month = DecodeMonth(int.Parse(datePart.AsSpan(2, 2)), year);
        var day = int.Parse(datePart.AsSpan(4, 2));
        if (month is null || day < 1 || day > DateTime.DaysInMonth(year, month.Value))
        {
            return null;
        }

        return new DateOnly(year, month.Value, day);
    }

    /// <summary>Post-1954 (4-digit suffix): YY 00-53 → 2000-2053, YY 54-99 → 1954-1999; pre-1954: always 1900s.</summary>
    private static int FullYear(int yy, bool isPost1954) => isPost1954 && yy <= 53 ? 2000 + yy : 1900 + yy;

    /// <summary>Women +50; from 2004 the daily series may be used up, then +20 is added (men 21–32, women 71–82).</summary>
    private static int? DecodeMonth(int month, int fullYear) => month switch
    {
        >= 1 and <= 12 => month,
        >= 51 and <= 62 => month - 50,
        >= 21 and <= 32 when fullYear >= 2004 => month - 20,
        >= 71 and <= 82 when fullYear >= 2004 => month - 70,
        _ => null
    };
}
