namespace Tabormat.Application.Settings;

/// <summary>
/// Verification of the sender of incoming mail (D-094), section <c>MailVerification</c>. Environment variables
/// <c>MailVerification__*</c> (docs/ARCHITECTURE.md §9). The verification is only a warning for the organizer: whatever happens here,
/// the message is accepted.
/// </summary>
public class MailVerificationSettings
{
    public const string SectionName = "MailVerification";

    /// <summary>
    /// Is the sender verified? Off: <see cref="Models.SenderVerificationStatus.Unknown"/> with the cause
    /// <see cref="Models.SenderVerificationCause.Disabled"/> and no DNS query. For environments without reliable public DNS (the
    /// e2e stack).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>IP addresses of the DNS servers to ask (<c>MailVerification__DnsServers__0</c>…); empty = the servers of the system.</summary>
    public string[] DnsServers { get; set; } = [];

    /// <summary>How long one DNS query may take, per attempt (SPF and DKIM/DMARC alike).</summary>
    public int DnsQueryTimeoutSeconds { get; set; } = 2;

    /// <summary>How long the SPF check may take altogether; after it SPF is a temporary error and the rest is still evaluated.</summary>
    public int SpfTimeoutSeconds { get; set; } = 5;

    /// <summary>How long the whole verification may take; after it the result is Unknown (timeout).</summary>
    public int TotalTimeoutSeconds { get; set; } = 10;

    /// <summary>How long a DKIM key or DMARC record answer from DNS is kept (answers and non-existent names; never failures).</summary>
    public int DnsCacheMinutes { get; set; } = 5;
}
