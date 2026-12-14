using System.Text.Json;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>
/// Regression: a Local DateTime (DateTime.Today in the browser) was serialized with "+02:00" and the UTC server read the
/// invoice due date as the previous day.
/// </summary>
[TestFixture]
public class CalendarDateTests
{
    [TestCase(DateTimeKind.Local)]
    [TestCase(DateTimeKind.Utc)]
    [TestCase(DateTimeKind.Unspecified)]
    public void Of_KeepsTheCalendarDay_AsAnUnspecifiedMidnight(DateTimeKind kind)
    {
        var result = CalendarDate.Of(new DateTime(2026, 10, 21, 23, 30, 0, kind));

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(new DateTime(2026, 10, 21)));
            Assert.That(result.Kind, Is.EqualTo(DateTimeKind.Unspecified));
        });
    }

    [Test]
    public void Of_SerializesWithoutAnOffset()
    {
        var local = new DateTime(2026, 10, 21, 0, 0, 0, DateTimeKind.Local);

        Assert.That(JsonSerializer.Serialize(CalendarDate.Of(local)), Is.EqualTo("\"2026-10-21T00:00:00\""));
    }

    [Test]
    public void Today_IsAnUnspecifiedMidnight()
    {
        // 22:30 UTC is already the next day in Prague: the browser's calendar day, not the UTC one.
        var today = CalendarDate.Today(Tabormat.Frontend.Tests.TestDoubles.TestClock.InPrague());

        Assert.Multiple(() =>
        {
            Assert.That(today, Is.EqualTo(Tabormat.Frontend.Tests.TestDoubles.TestClock.TodayMidnight));
            Assert.That(today.Kind, Is.EqualTo(DateTimeKind.Unspecified));
            Assert.That(today.TimeOfDay, Is.EqualTo(TimeSpan.Zero));
        });
    }
}
