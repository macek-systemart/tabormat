namespace Tabormat.Application.Services;

/// <summary>
/// Calendar dates as people in the Czech Republic see them. The database stores UTC; documents (invoice dates, due
/// dates, number years) follow the Europe/Prague calendar day.
/// </summary>
public static class PragueTime
{
    public static TimeZoneInfo Zone { get; } = FindZone();

    /// <summary>
    /// Prague calendar date of a value coming from the API or the database: a UTC (or local) instant is converted;
    /// an unspecified value (a date picked in the UI, e.g. "2026-11-04T00:00:00") is already a Prague calendar date.
    /// </summary>
    public static DateTime ToPragueDate(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => TimeZoneInfo.ConvertTimeFromUtc(value, Zone).Date,
        DateTimeKind.Local => TimeZoneInfo.ConvertTime(value, Zone).Date,
        _ => value.Date,
    };

    /// <summary>
    /// A calendar date (invoice issue or due date) as stored in the database: the Prague calendar date of the value
    /// (see <see cref="ToPragueDate"/>) at 00:00 labelled UTC, the shape a date without offset ("2026-10-21") gets.
    /// Clients may send any offset (an old cached frontend sent the browser's local midnight, "2026-10-21T00:00:00+02:00",
    /// which a UTC server read as 20. 10. 22:00); documents print the stored value as it is, so it must be the date itself.
    /// </summary>
    public static DateTime ToStoredCalendarDate(DateTime value) => DateTime.SpecifyKind(ToPragueDate(value), DateTimeKind.Utc);

    /// <summary>
    /// Prague wall-clock time of an instant stored in the database (consent or submission time). Stored instants are UTC;
    /// an unspecified value is taken as UTC as well (as <c>TabormatDbContext</c> stores it), a local one is converted.
    /// </summary>
    public static DateTime ToPragueTime(DateTime instant) => TimeZoneInfo.ConvertTimeFromUtc(
        instant.Kind == DateTimeKind.Local ? instant.ToUniversalTime() : DateTime.SpecifyKind(instant, DateTimeKind.Utc), Zone);

    /// <summary>UTC instant at which the given Prague calendar day starts.</summary>
    public static DateTime StartOfDayUtc(DateTime pragueDate) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(pragueDate.Date, DateTimeKind.Unspecified), Zone);

    private static TimeZoneInfo FindZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
        }
        catch (TimeZoneNotFoundException)
        {
            // Windows without ICU time zone mapping.
            return TimeZoneInfo.FindSystemTimeZoneById("Central Europe Standard Time");
        }
    }
}
