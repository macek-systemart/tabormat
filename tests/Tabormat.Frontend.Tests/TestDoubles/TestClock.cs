using Microsoft.Extensions.Time.Testing;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// Fixed clock for pages that read "today" from <see cref="TimeProvider"/>. The default instant is 00:30 on 15 July 2026
/// in Prague (CEST) = 22:30 UTC on 14 July, so a page that used the UTC date or the machine's date instead of the
/// browser (Prague) calendar day would show the 14th.
/// </summary>
public static class TestClock
{
    public static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    public static readonly DateTimeOffset PragueJustAfterMidnight = new(2026, 7, 14, 22, 30, 0, TimeSpan.Zero);

    /// <summary>The Prague calendar day of <see cref="PragueJustAfterMidnight"/>.</summary>
    public static readonly DateOnly Today = new(2026, 7, 15);

    /// <summary><see cref="Today"/> as an unspecified-kind midnight, the shape the pages send as a calendar date.</summary>
    public static readonly DateTime TodayMidnight = new(2026, 7, 15, 0, 0, 0, DateTimeKind.Unspecified);

    public static FakeTimeProvider InPrague(DateTimeOffset? utcNow = null)
    {
        var clock = new FakeTimeProvider(utcNow ?? PragueJustAfterMidnight);
        clock.SetLocalTimeZone(Prague);
        return clock;
    }
}
