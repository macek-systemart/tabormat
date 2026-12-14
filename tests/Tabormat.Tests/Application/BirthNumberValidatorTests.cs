using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

[TestFixture]
public class BirthNumberValidatorTests
{
    private const string InvalidFormat = "Rodné číslo nemá platný formát (očekávaný formát: YYMMDD/XXXX).";
    private const string InvalidMonth = "Rodné číslo obsahuje neplatný měsíc.";
    private const string InvalidDay = "Rodné číslo obsahuje neplatný den.";
    private const string InvalidChecksum = "Rodné číslo nemá platný kontrolní součet (není dělitelné 11).";

    private readonly BirthNumberValidator _validator = new();

    // The field is optional; with or without the slash, surrounding spaces trimmed. A 10-digit number (from 1954) must be
    // divisible by 11, a 9-digit one (before 1954) has no checksum. Women have month + 50; day 31 is not checked per
    // month. Since 2004 (zákon 133/2000 Sb. § 13, regression domain#23) the month may also be + 20 / + 70.
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("900101/0007", Description = "man, 9001010007 % 11 == 0")]
    [TestCase("9001010007")]
    [TestCase("  900101/0007  ")]
    [TestCase("905101/0001", Description = "woman, month 51")]
    [TestCase("9051010001")]
    [TestCase("901201/0007", Description = "man, December")]
    [TestCase("906201/0001", Description = "woman, December (month 62)")]
    [TestCase("900131/0010", Description = "day 31")]
    [TestCase("530101/001", Description = "before 1954, 9 digits, no checksum")]
    [TestCase("530101001")]
    [TestCase("535101/001", Description = "woman before 1954")]
    [TestCase("102315/1008", Description = "boy, 15. 3. 2010, month 23 = March + 20")]
    [TestCase("127504/1009", Description = "girl, 4. 5. 2012, month 75 = May + 70")]
    [TestCase("960229/0005", Description = "29. 2. 1996, a leap year")]
    [TestCase("000229/0002", Description = "29. 2. 2000, a leap year (divisible by 400)")]
    [TestCase("040229/0009", Description = "29. 2. 2004, a leap year")]
    public void ValidateBirthNumber_ValidOrEmpty_Passes(string? birthNumber)
    {
        var result = _validator.ValidateBirthNumber(birthNumber);

        Assert.That(result.IsValid, Is.True, string.Join(", ", result.Errors));
    }

    [TestCase("12345", InvalidFormat, Description = "too short")]
    [TestCase("90010100111", InvalidFormat, Description = "too long")]
    [TestCase("9001AB/0011", InvalidFormat, Description = "letters")]
    [TestCase("900/101/0011", InvalidFormat, Description = "two slashes")]
    [TestCase("/", InvalidFormat)]
    [TestCase("900001/0013", InvalidMonth, Description = "month 00")]
    [TestCase("901301/0016", InvalidMonth, Description = "month 13")]
    [TestCase("905001/0019", InvalidMonth, Description = "month 50, women start at 51")]
    [TestCase("906301/0010", InvalidMonth, Description = "month 63, women end at 62")]
    [TestCase("952315/1000", InvalidMonth, Description = "1995: + 20 did not exist yet")]
    [TestCase("032315/1004", InvalidMonth, Description = "2003: + 20 did not exist yet")]
    [TestCase("900100/0012", InvalidDay, Description = "day 00")]
    [TestCase("900132/0018", InvalidDay, Description = "day 32")]
    // Audit P7: only "day <= 31" was checked, so 31. 2. passed the form and the API
    [TestCase("150231/0000", InvalidDay, Description = "31. 2. 2015 (the audit's example)")]
    [TestCase("900230/0000", InvalidDay, Description = "30. 2.")]
    [TestCase("900229/0000", InvalidDay, Description = "29. 2. 1990, not a leap year")]
    [TestCase("150229/0000", InvalidDay, Description = "29. 2. 2015, not a leap year")]
    [TestCase("530229/001", InvalidDay, Description = "29. 2. 1953, 9 digits")]
    [TestCase("900431/0000", InvalidDay, Description = "31. 4.")]
    [TestCase("905631/0000", InvalidDay, Description = "woman, 31. 6.: month 56")]
    [TestCase("900101/0008", InvalidChecksum, Description = "9001010008 % 11 == 1")]
    [TestCase("9001010008", InvalidChecksum)]
    public void ValidateBirthNumber_Invalid_ReturnsExactError(string birthNumber, string expectedError)
    {
        var result = _validator.ValidateBirthNumber(birthNumber);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Errors, Is.EqualTo(new[] { expectedError }));
    }

    // 10 digits: YY <= 53 is 20YY, otherwise 19YY; 9 digits are always 19YY. The date is a UTC calendar date.
    [TestCase("900101/0007", 1990, 1, 1)]
    [TestCase("9001010007", 1990, 1, 1)]
    [TestCase("  900101/0007  ", 1990, 1, 1)]
    [TestCase("905101/0004", 1990, 1, 1, Description = "woman, month 51")]
    [TestCase("150315/1230", 2015, 3, 15)]
    [TestCase("400315/123", 1940, 3, 15, Description = "9 digits")]
    [TestCase("540101/0008", 1954, 1, 1, Description = "YY 54 with 10 digits")]
    [TestCase("530101/0005", 2053, 1, 1, Description = "YY 53 with 10 digits")]
    [TestCase("102315/1008", 2010, 3, 15, Description = "month + 20")]
    [TestCase("127504/1009", 2012, 5, 4, Description = "month + 70")]
    public void ExtractDateOfBirth_ValidNumber_ReturnsTheUtcCalendarDate(string birthNumber, int year, int month, int day)
    {
        var result = _validator.ExtractDateOfBirth(birthNumber);

        Assert.That(result, Is.EqualTo(new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc)));
        Assert.That(result!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not-a-birth-number")]
    [TestCase("901301/0001", Description = "month 13")]
    [TestCase("900132/0001", Description = "day 32")]
    [TestCase("900230/0001", Description = "30 February")]
    [TestCase("150231/0000", Description = "31 February 2015")]
    [TestCase("900229/0000", Description = "29 February 1990")]
    public void ExtractDateOfBirth_NoValidDate_ReturnsNull(string? birthNumber)
    {
        Assert.That(_validator.ExtractDateOfBirth(birthNumber!), Is.Null);
    }
}
