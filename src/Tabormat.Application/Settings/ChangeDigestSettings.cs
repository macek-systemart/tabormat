namespace Tabormat.Application.Settings;

/// <summary>When and how the daily digest of the changes of sent applications goes to the organizers (D-144).</summary>
public class ChangeDigestSettings
{
    public const string SectionName = "ChangeDigest";

    /// <summary>The digest goes once a day at this time (UTC); the default 06:00 UTC is the start of the working day in Prague.</summary>
    public int RunHourUtc { get; set; } = 6;

    public int RunMinuteUtc { get; set; } = 0;

    /// <summary>
    /// A change younger than this is left alone: a parent's save has just written it and the immediate notification (<c>IApplicationChangeLogService.NotifyAsync</c>) marks it a moment later,
    /// so the digest never takes a row that is just being told about.
    /// </summary>
    public int GracePeriodMinutes { get; set; } = 10;

    /// <summary>The most changes one run takes (the rest wait for the next day); a run is a handful of rows in practice, this only bounds a backlog.</summary>
    public int MaxRowsPerRun { get; set; } = 2000;
}
