using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

// The rules of a Czech birth number shared by the API validator and the application wizard (audit P7).
[TestFixture]
public class BirthNumberTests
{
    [TestCase("900101/0007", BirthNumberProblem.None)]
    [TestCase("9001010007", BirthNumberProblem.None)]
    [TestCase("530101/001", BirthNumberProblem.None)]
    [TestCase("960229/0005", BirthNumberProblem.None, Description = "leap day 1996")]
    [TestCase("12345", BirthNumberProblem.Format)]
    [TestCase("9001AB/0011", BirthNumberProblem.Format)]
    [TestCase("９００１０１/０００７", BirthNumberProblem.Format, Description = "full-width digits")]
    [TestCase("901301/0016", BirthNumberProblem.Month)]
    [TestCase("150231/0000", BirthNumberProblem.Day, Description = "31. 2. 2015")]
    [TestCase("900229/0000", BirthNumberProblem.Day, Description = "29. 2. 1990")]
    [TestCase("900132/0018", BirthNumberProblem.Day)]
    [TestCase("900101/0008", BirthNumberProblem.Checksum)]
    public void Check_ReportsTheFirstProblem(string birthNumber, BirthNumberProblem expected)
    {
        Assert.That(BirthNumber.Check(birthNumber), Is.EqualTo(expected));
    }

    [Test]
    public void Check_ReportsTheDayBeforeTheChecksum()
    {
        // 1502310000 is not divisible by 11 either, but the impossible date is the more useful thing to tell
        Assert.That(BirthNumber.Check("150231/0000"), Is.EqualTo(BirthNumberProblem.Day));
    }

    [TestCase("900101/0007", 1990, 1, 1)]
    [TestCase("150315/1230", 2015, 3, 15)]
    [TestCase("905101/0004", 1990, 1, 1, Description = "woman")]
    [TestCase("102315/1008", 2010, 3, 15, Description = "month + 20")]
    [TestCase("400315/123", 1940, 3, 15, Description = "9 digits")]
    public void DateOfBirth_ReturnsTheEncodedDate(string birthNumber, int year, int month, int day)
    {
        Assert.That(BirthNumber.DateOfBirth(birthNumber), Is.EqualTo(new DateOnly(year, month, day)));
    }

    [TestCase("")]
    [TestCase("nonsense")]
    [TestCase("150231/0000", Description = "31. 2.")]
    [TestCase("901301/0001")]
    public void DateOfBirth_IsNullWithoutAValidDate(string birthNumber)
    {
        Assert.That(BirthNumber.DateOfBirth(birthNumber), Is.Null);
    }

    [TestCase("900101/0007", true)]
    [TestCase("9001010007", true)]
    [TestCase("9001010", false)]
    [TestCase("abc", false)]
    public void HasBirthNumberShape_DistinguishesACompleteLookingEntry(string text, bool expected)
    {
        Assert.That(BirthNumber.HasBirthNumberShape(text), Is.EqualTo(expected));
    }
}
