using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

[TestFixture]
public class PragueTimeTests
{
    [Test]
    public void ToPragueDate_UtcLateEveningInWinter_IsNextPragueDay()
    {
        var value = new DateTime(2026, 11, 3, 23, 0, 0, DateTimeKind.Utc); // 00:00 CET on 4. 11.

        Assert.That(PragueTime.ToPragueDate(value), Is.EqualTo(new DateTime(2026, 11, 4)));
    }

    [Test]
    public void ToPragueDate_UtcLateEveningInSummer_IsNextPragueDay()
    {
        var value = new DateTime(2026, 7, 9, 22, 0, 0, DateTimeKind.Utc); // 00:00 CEST on 10. 7.

        Assert.That(PragueTime.ToPragueDate(value), Is.EqualTo(new DateTime(2026, 7, 10)));
    }

    [Test]
    public void ToPragueDate_UtcMidnight_IsTheSamePragueDay()
    {
        var value = new DateTime(2026, 11, 4, 0, 0, 0, DateTimeKind.Utc); // 01:00 CET

        Assert.That(PragueTime.ToPragueDate(value), Is.EqualTo(new DateTime(2026, 11, 4)));
    }

    [Test]
    public void ToPragueDate_UnspecifiedDate_IsTakenAsPragueCalendarDate()
    {
        var value = new DateTime(2026, 11, 4, 0, 0, 0, DateTimeKind.Unspecified);

        Assert.That(PragueTime.ToPragueDate(value), Is.EqualTo(new DateTime(2026, 11, 4)));
    }

    // Regression (I2-invoicing#4, review frontend#4): an invoice date sent with the browser's offset was stored as the UTC
    // instant, i.e. the previous day. The stored calendar date is the Prague date at 00:00 labelled UTC, whatever the
    // kind of the incoming value (Local from a JSON offset, Utc from the form binder, Unspecified from the current client).
    [TestCase("2026-10-21T00:00:00+02:00", DateTimeKind.Local, "2026-10-21")]
    [TestCase("2026-10-21T00:00:00+02:00", DateTimeKind.Utc, "2026-10-21")]
    [TestCase("2026-03-01T23:30:00+01:00", DateTimeKind.Utc, "2026-03-01")]
    [TestCase("2026-02-28T23:30:00Z", DateTimeKind.Utc, "2026-03-01")]
    [TestCase("2026-07-01T00:30:00+02:00", DateTimeKind.Local, "2026-07-01")]
    public void ToStoredCalendarDate_ValueWithOffset_IsPragueDateAtUtcMidnight(string value, DateTimeKind kind, string expected)
    {
        var instant = DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        var input = kind == DateTimeKind.Local ? instant.LocalDateTime : instant.UtcDateTime;

        var stored = PragueTime.ToStoredCalendarDate(input);

        Assert.That(stored, Is.EqualTo(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.That(stored.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [Test]
    public void ToStoredCalendarDate_UnspecifiedDateWithTime_KeepsTheDate()
    {
        var stored = PragueTime.ToStoredCalendarDate(new DateTime(2026, 3, 1, 23, 30, 0, DateTimeKind.Unspecified));

        Assert.That(stored, Is.EqualTo(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.That(stored.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [Test]
    public void StartOfDayUtc_WinterAndSummer_UsesTheRightOffset()
    {
        Assert.That(PragueTime.StartOfDayUtc(new DateTime(2026, 11, 4)),
            Is.EqualTo(new DateTime(2026, 11, 3, 23, 0, 0, DateTimeKind.Utc)));
        Assert.That(PragueTime.StartOfDayUtc(new DateTime(2026, 7, 10)),
            Is.EqualTo(new DateTime(2026, 7, 9, 22, 0, 0, DateTimeKind.Utc)));
    }
}
