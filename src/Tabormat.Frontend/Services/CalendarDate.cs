namespace Tabormat.Frontend.Services;

/// <summary>
/// Date-only values (invoice issue/due dates) sent to the API. In WebAssembly <see cref="DateTime.Today"/> has
/// <see cref="DateTimeKind.Local"/> (browser time zone), which System.Text.Json serializes with an offset
/// (<c>2026-10-21T00:00:00+02:00</c>); the UTC server then reads it as the previous day. Values produced here are
/// <see cref="DateTimeKind.Unspecified"/> midnights, serialized without offset, so the server keeps the calendar day.
/// </summary>
public static class CalendarDate
{
    /// <summary>
    /// Today's date in the user's (browser) calendar, without time zone. Read from the injected
    /// <see cref="TimeProvider"/> every time it is needed: a page left open over midnight must not keep yesterday.
    /// </summary>
    public static DateTime Today(TimeProvider clock) =>
        DateTime.SpecifyKind(clock.GetLocalNow().Date, DateTimeKind.Unspecified);

    /// <summary><see cref="Today(TimeProvider)"/> as a <see cref="DateOnly"/>.</summary>
    public static DateOnly TodayDate(TimeProvider clock) => DateOnly.FromDateTime(Today(clock));

    /// <summary>The calendar day of <paramref name="value"/> as it is shown to the user, without time zone.</summary>
    public static DateTime Of(DateTime value) => DateTime.SpecifyKind(value.Date, DateTimeKind.Unspecified);

    /// <summary>
    /// A day for a date parameter of the generated client (NSwag types it as <see cref="DateTimeOffset"/> and writes it with the format "s", the digits of the clock without an offset): midnight of
    /// the day with offset zero, so the digits are the day itself in every browser time zone.
    /// </summary>
    public static DateTimeOffset ForQuery(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}
