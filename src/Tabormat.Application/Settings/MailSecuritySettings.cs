namespace Tabormat.Application.Settings;

/// <summary>
/// Rules for the mail servers an organizer names (D-095).
/// </summary>
public class MailSecuritySettings
{
    public const string SectionName = "MailSecurity";

    /// <summary>
    /// Dev/e2e only: lifts the rules of <c>ExternalMailHostPolicy</c> (private and loopback addresses, names without a dot, any port)
    /// and lets the worker use a server without TLS for the organizer's mail, so the test mail servers in Docker and on loopback work.
    /// Default false; <see cref="MailSecuritySettingsValidator"/> refuses it outside Development, E2E and IntegrationTests. It changes
    /// nothing for the platform's own SMTP.
    /// </summary>
    public bool AllowPrivateHosts { get; set; }
}
