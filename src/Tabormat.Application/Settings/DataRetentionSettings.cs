namespace Tabormat.Application.Settings;

public class DataRetentionSettings
{
    public const string SectionName = "DataRetention";

    /// <summary>
    /// Zásady ochrany osobních údajů: „Provozní logy: 90 dní“. Tolik dní po vypršení se drží tokeny pro reset hesla a refresh
    /// tokeny (záznamy o přihlašování), pak se mažou.
    /// </summary>
    public int OperationalLogRetentionDays { get; set; } = 90;

    public int RunHourUtc { get; set; } = 3;

    public int RunMinuteUtc { get; set; } = 30;
}
