namespace Tabormat.Application.Settings;

/// <summary>
/// The first-run setup (section <c>Setup</c>, environment variable <c>Setup__Token</c>). The token proves that whoever opens
/// <c>/setup</c> on a public address is the one who installed the instance. Without a configured token the instance makes one at its first start
/// without an organizer, logs it and keeps it in <c>&lt;DataPath&gt;/setup-token</c>.
/// </summary>
public class SetupSettings
{
    public const string SectionName = "Setup";

    /// <summary>The shortest token that is accepted (a generated one has 256 bits).</summary>
    public const int MinimumTokenLength = 16;

    /// <summary>The token of the environment; empty = the instance generates one.</summary>
    public string Token { get; set; } = string.Empty;
}
