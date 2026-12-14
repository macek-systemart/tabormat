using System.Globalization;

namespace Tabormat.Frontend.Services;

/// <summary>
/// Timestamps (sent, uploaded, submitted, consented, updated at) are stored in UTC and shown in Europe/Prague,
/// independently of the browser's time zone. Not for calendar dates (camp term, invoice issue/due date, birth date):
/// those are days, not instants, and converting them would shift the day (D-028).
/// </summary>
public static class PragueTime
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");
    private static readonly TimeZoneInfo Zone = ResolveZone();

    /// <summary>The instant in Prague local time. A value without <see cref="DateTimeKind"/> is UTC (API/DB convention).</summary>
    public static DateTime ToPrague(DateTime timestamp)
    {
        var utc = timestamp.Kind switch
        {
            DateTimeKind.Utc => timestamp,
            DateTimeKind.Local => timestamp.ToUniversalTime(),
            _ => DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)
        };
        return TimeZoneInfo.ConvertTimeFromUtc(utc, Zone);
    }

    /// <summary>
    /// The UTC instant of a Prague wall-clock time (a time picked in the form, B-014). A time that does not exist (the
    /// hour skipped when summer time starts) is the same time an hour later, as the clock shows it after the change.
    /// </summary>
    public static DateTime FromPrague(DateTime pragueLocal)
    {
        var local = DateTime.SpecifyKind(pragueLocal, DateTimeKind.Unspecified);
        if (Zone.IsInvalidTime(local))
            local = local.AddHours(1);
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(local, Zone), DateTimeKind.Utc);
    }

    /// <summary>The UTC instant at which the Prague calendar day starts.</summary>
    public static DateTime StartOfDayUtc(DateOnly pragueDay) => FromPrague(pragueDay.ToDateTime(TimeOnly.MinValue));

    /// <summary>„15.06.2025 12:30“ in Prague time.</summary>
    public static string FormatDateTime(DateTime timestamp) => ToPrague(timestamp).ToString("dd.MM.yyyy HH:mm", Czech);

    /// <summary>„15.06.2025“ – the Prague calendar day of the instant.</summary>
    public static string FormatDate(DateTime timestamp) => ToPrague(timestamp).ToString("dd.MM.yyyy", Czech);

    /// <summary><see cref="FormatDateTime(DateTime)"/>, or null without a value (callers add their own placeholder).</summary>
    public static string? FormatDateTime(DateTime? timestamp) => timestamp is { } value ? FormatDateTime(value) : null;

    /// <summary><see cref="FormatDate(DateTime)"/>, or null without a value (callers add their own placeholder).</summary>
    public static string? FormatDate(DateTime? timestamp) => timestamp is { } value ? FormatDate(value) : null;

    private static TimeZoneInfo ResolveZone()
    {
        // IANA id (browser/WebAssembly, Linux, Windows with ICU); the Windows id is the fallback for older Windows.
        foreach (var id in new[] { "Europe/Prague", "Central Europe Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
                // This id is unknown here: try the next one.
            }
            catch (InvalidTimeZoneException)
            {
                // This id's data is broken here: try the next one.
            }
        }

        // Last resort: CET/CEST rules are not available, keep at least the standard offset.
        return TimeZoneInfo.CreateCustomTimeZone("Europe/Prague", TimeSpan.FromHours(1), "Europe/Prague", "Europe/Prague");
    }
}
