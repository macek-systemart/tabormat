namespace Tabormat.Application.Settings;

/// <summary>Limits for sending through an organizer's own SMTP server (D-095). The SMTP of the instance has <see cref="SmtpSettings"/>.</summary>
public class OwnSmtpSettings
{
    public const string SectionName = "OwnSmtp";

    /// <summary>
    /// The longest wait for one step of the attempt: the connection, each answer of the server. A server of an organizer that does not
    /// answer must not hold the dispatcher (50 e-mails × 30 s would block it for 25 minutes).
    /// </summary>
    public int TimeoutSeconds { get; set; } = 15;

    /// <summary>The longest the whole attempt may take (name check, connection, TLS, login, the message); beyond it the attempt fails and the e-mail is tried again later.</summary>
    public int TotalTimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// After a failed attempt the e-mails of that server wait for this long, then one e-mail tries the server again (circuit breaker, per host,
    /// port and login).
    /// </summary>
    public int BreakerMinutes { get; set; } = 15;
}
