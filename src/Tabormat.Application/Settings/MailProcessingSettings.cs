using Tabormat.Application.Services.InboundMail;

namespace Tabormat.Application.Settings;

/// <summary>
/// Processing of the stored inbound messages (E2c, D-096), section <c>MailProcessing</c>: how the background service takes the
/// messages of the queue and what it accepts of their structure. The limits are generous on purpose: a message of a parent never
/// hits them, they are there against messages built to exhaust memory. Environment variables <c>MailProcessing__*</c>
/// (docs/ARCHITECTURE.md §9); the defaults need no setting.
/// </summary>
public class MailProcessingSettings
{
    public const string SectionName = "MailProcessing";

    /// <summary>How often the service looks at the queue when nothing wakes it (a stored message wakes it at once).</summary>
    public int PollIntervalSeconds { get; set; } = 10;

    /// <summary>The most messages one round takes; a full round is followed by another at once.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>
    /// How many times a message is tried. A try is counted when the message is taken, so a message that kills the process every
    /// time ends as failed instead of looping through restarts.
    /// </summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>How long after a failed try the message waits for the next one.</summary>
    public int RetryDelaySeconds { get; set; } = 60;

    /// <summary>
    /// How long a message may stay in <c>Processing</c> before it counts as stuck (the process died with it) and is taken again.
    /// Time based, not a reset at start: two API instances run side by side during a deploy.
    /// </summary>
    public int StuckAfterMinutes { get; set; } = 10;

    /// <summary>The most MIME parts (leaves, multiparts and attached messages) of one message.</summary>
    public int MaxParts { get; set; } = 500;

    /// <summary>The deepest nesting of multiparts and attached messages.</summary>
    public int MaxDepth { get; set; } = 20;

    /// <summary>The most header lines of the message and all its parts together.</summary>
    public int MaxHeaders { get; set; } = 5_000;

    /// <summary>The longest single header in bytes (the parser throws at it; MimeKit's own default is 16 KB).</summary>
    public int MaxHeaderLength { get; set; } = 65_536;

    /// <summary>The longest text body that is stored in characters; a longer one is cut and says so.</summary>
    public int MaxTextChars { get; set; } = 500_000;

    /// <summary>The longest HTML body that is stored in characters; a longer one is not stored at all (a cut HTML is not HTML), the text is still made from it.</summary>
    public int MaxHtmlChars { get; set; } = 1_000_000;

    /// <summary>
    /// Domains of the system mail of the instance (e.g. the domain of <c>Smtp:FromEmail</c> of the e-mail service): an automatic message
    /// that claims to come from one of them is dropped, it is a loop.
    /// </summary>
    public string[] SystemDomains { get; set; } = [];

    public InboundMailLimits Limits => new(MaxParts, MaxDepth, MaxHeaders, MaxHeaderLength, MaxTextChars, MaxHtmlChars);

    /// <summary>The system domains, trimmed, lower case, without blanks (an environment variable left empty) and duplicates.</summary>
    public IReadOnlyList<string> NormalizedSystemDomains() =>
        SystemDomains
            .Where(domain => !string.IsNullOrWhiteSpace(domain))
            .Select(domain => domain.Trim().TrimEnd('.').ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();
}
