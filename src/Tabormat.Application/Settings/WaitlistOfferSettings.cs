namespace Tabormat.Application.Settings;

/// <summary>The background service that closes the offers of a place the parent did not answer in time (D-129).</summary>
public class WaitlistOfferSettings
{
    public const string SectionName = "WaitlistOffers";

    /// <summary>How often the service looks for offers whose time has passed. An offer holds its place only until its time whatever the interval is, so this only says how soon the organizer hears about it.</summary>
    public int IntervalMinutes { get; set; } = 10;

    /// <summary>How many lapsed offers one run closes; the rest waits for the next run.</summary>
    public int BatchSize { get; set; } = 100;
}
