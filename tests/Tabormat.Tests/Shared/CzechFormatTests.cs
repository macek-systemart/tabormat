using System.Globalization;
using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

// Audit O22/P9: amounts in server messages and e-mails came out in the culture of the process ("4500.00" in a container
// without a locale). The formatter is cs-CZ whatever the culture of the thread.
[TestFixture]
public class CzechFormatTests
{
    private CultureInfo _previous = null!;

    [SetUp]
    public void SetUp()
    {
        _previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    [TearDown]
    public void TearDown() => CultureInfo.CurrentCulture = _previous;

    [TestCase(4500, "4 500,00")]
    [TestCase(1490.5, "1 490,50")]
    [TestCase(0, "0,00")]
    [TestCase(1234567.891, "1 234 567,89")]
    public void Amount_HasCzechGroupingAndTwoDecimals(double value, string expected) =>
        Assert.That(CzechFormat.Amount((decimal)value), Is.EqualTo(expected));

    [TestCase("CZK", "4 500,00 Kč")]
    [TestCase(null, "4 500,00 Kč")]
    [TestCase("Kč", "4 500,00 Kč")]
    [TestCase("eur", "4 500,00 EUR")]
    public void Money_KeepsTheNumberAndTheSymbolTogether(string? currency, string expected) =>
        Assert.That(CzechFormat.Money(4500m, currency), Is.EqualTo(expected));

    // The price of the app and the poster: whole crowns without decimals, haléře kept, „Kč“ never apart from the number.
    [TestCase("4500", "CZK", "4\u00a0500\u00a0Kč")]
    [TestCase("4500.50", "CZK", "4\u00a0500,50\u00a0Kč")]
    [TestCase("0", null, "0\u00a0Kč")]
    [TestCase("12", "eur", "12\u00a0EUR")]
    public void Price_IsWholeCrownsOrWithHalere_WithTheSymbol(string value, string? currency, string expected) =>
        Assert.That(CzechFormat.Price(decimal.Parse(value, CultureInfo.InvariantCulture), currency), Is.EqualTo(expected));

    [TestCase("200.00", "200")]
    [TestCase("2.5", "2,5")]
    [TestCase("0", "0")]
    [TestCase("-1.25", "-1,25")]
    [TestCase("1200.50", "1 200,5")]
    [TestCase("4990", "4 990")]
    public void Number_DropsTrailingZeros(string value, string expected) =>
        Assert.That(CzechFormat.Number(decimal.Parse(value, CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    // D-051/D-068: a one-day event reads as one date, not „14.01.2027 – 14.01.2027“ (the time of day does not matter).
    [Test]
    public void Term_OneDayEvent_IsOneDate() =>
        Assert.That(CzechFormat.Term(new DateTime(2027, 1, 14, 8, 0, 0), new DateTime(2027, 1, 14, 18, 0, 0)), Is.EqualTo("14.01.2027"));

    [Test]
    public void Term_SeveralDays_IsARange() =>
        Assert.That(CzechFormat.Term(new DateTime(2027, 1, 24), new DateTime(2027, 1, 31)), Is.EqualTo("24.01.2027 – 31.01.2027"));
}
