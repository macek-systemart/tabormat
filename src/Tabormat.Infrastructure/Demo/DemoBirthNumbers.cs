namespace Tabormat.Infrastructure.Demo;

/// <summary>
/// Fictional, valid birth numbers of the demo children (the former e2e helper <c>api.birthNumber</c>, without its randomness): <c>YYMMDD/XXXX</c> of the
/// date of birth, the month raised by 50 for a girl, and the ten digits divisible by 11. The serial makes the number of each child its own and the same at
/// every seed, so a child with several applications keeps one number.
/// </summary>
internal static class DemoBirthNumbers
{
    public static string For(DateOnly dateOfBirth, bool female, int serial)
    {
        if (serial is < 0 or > 900)
        {
            throw new ArgumentOutOfRangeException(nameof(serial), serial, "The serial must leave the suffix four digits long.");
        }

        var month = dateOfBirth.Month + (female ? 50 : 0);
        var date = (dateOfBirth.Year % 100) * 10000L + month * 100L + dateOfBirth.Day;
        var number = date * 10000L;
        var offset = (11 - (int)(number % 11)) % 11;
        var suffix = offset + 11 * serial;
        return $"{date:000000}/{suffix:0000}";
    }
}
