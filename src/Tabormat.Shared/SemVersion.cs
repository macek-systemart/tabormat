using System.Globalization;
using System.Text.RegularExpressions;

namespace Tabormat.Shared;

/// <summary>
/// A version by Semantic Versioning 2.0.0 (<c>MAJOR.MINOR.PATCH[-PRERELEASE][+BUILD]</c>, https://semver.org): the version of the build, the newest
/// version of <c>latest.json</c>. The parse is strict (no <c>v</c>, no leading zero, no blank identifier) and the order is the precedence of the
/// specification: a prerelease is lower than its release, the build metadata does not count.
/// </summary>
public sealed partial record SemVersion : IComparable<SemVersion>
{
    private SemVersion(int major, int minor, int patch, string prerelease, string build)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = prerelease;
        Build = build;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    /// <summary>The prerelease after <c>-</c> (e.g. <c>rc.1</c>, <c>dev</c>), empty for a release.</summary>
    public string Prerelease { get; }

    /// <summary>The build metadata after <c>+</c> (e.g. a git SHA), empty without it; it takes no part in the order.</summary>
    public string Build { get; }

    public bool IsPrerelease => Prerelease.Length > 0;

    // The regular expression the specification recommends (semver.org, FAQ), anchored to the whole text, with [0-9] for \d (which would take any Unicode digit) and \z for $ (which would let a closing line break through).
    [GeneratedRegex(
        @"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-((?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*))*))?(?:\+([0-9a-zA-Z-]+(?:\.[0-9a-zA-Z-]+)*))?\z",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Pattern();

    /// <summary>The longest text that is read as a version; nothing longer is a version of this software.</summary>
    public const int MaxLength = 256;

    /// <summary>Reads <paramref name="value"/> as a whole version; false for anything else (blank, too long, a <c>v</c> prefix, a number too big).</summary>
    public static bool TryParse(string? value, out SemVersion version)
    {
        version = null!;
        if (string.IsNullOrEmpty(value) || value.Length > MaxLength)
        {
            return false;
        }

        Match match;
        try
        {
            match = Pattern().Match(value);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        if (!match.Success
            || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            || !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        version = new SemVersion(major, minor, patch, match.Groups[4].Value, match.Groups[5].Value);
        return true;
    }

    /// <summary>The precedence of the specification (§11): the numbers, then a release above its prereleases, then the prerelease identifiers one by one.</summary>
    public int CompareTo(SemVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var core = Major != other.Major ? Major.CompareTo(other.Major)
            : Minor != other.Minor ? Minor.CompareTo(other.Minor)
            : Patch.CompareTo(other.Patch);
        if (core != 0)
        {
            return core;
        }

        if (IsPrerelease != other.IsPrerelease)
        {
            return IsPrerelease ? -1 : 1;
        }

        return ComparePrerelease(Prerelease, other.Prerelease);
    }

    private static int ComparePrerelease(string left, string right)
    {
        var a = left.Split('.');
        var b = right.Split('.');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var aNumeric = a[i].All(char.IsAsciiDigit);
            var bNumeric = b[i].All(char.IsAsciiDigit);
            int result;
            if (aNumeric && bNumeric)
            {
                // Without leading zeros the longer number is the bigger one, so no identifier is too big to compare.
                result = a[i].Length != b[i].Length ? a[i].Length.CompareTo(b[i].Length) : string.CompareOrdinal(a[i], b[i]);
            }
            else if (aNumeric != bNumeric)
            {
                result = aNumeric ? -1 : 1;
            }
            else
            {
                result = string.CompareOrdinal(a[i], b[i]);
            }

            if (result != 0)
            {
                return Math.Sign(result);
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    public static bool operator <(SemVersion left, SemVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(SemVersion left, SemVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(SemVersion left, SemVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(SemVersion left, SemVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() =>
        $"{Major}.{Minor}.{Patch}{(IsPrerelease ? "-" + Prerelease : "")}{(Build.Length > 0 ? "+" + Build : "")}";
}
