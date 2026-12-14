namespace Tabormat.Application.Settings;

/// <summary>
/// The SMTP server of the instance itself (<c>Smtp__*</c>): optional. In the box it is empty and the e-mails go through the organizer's own SMTP
/// server (the setup wizard, the mail settings); an operator with a relay, the tests and the e2e stack set it. It is used for an e-mail that has no
/// organizer's SMTP of its own to go through, and an e-mail that has no way out waits in the outbox until the mail is set up.
/// </summary>
public class SmtpSettings
{
    public const string SectionName = "Smtp";

    public bool Enabled { get; set; } = true;

    /// <summary>Empty = no SMTP server of the instance.</summary>
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public bool UseSsl { get; set; } = true;
    /// <summary>The address the e-mails of the instance come from; required with <see cref="Host"/> (no default address of a domain the instance does not own).</summary>
    public string FromEmail { get; set; } = string.Empty;

    /// <summary>The name of the sender; empty = the name of the organization of the instance (the brand), or the name of the software without one.</summary>
    public string FromName { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>The instance has an SMTP server to send through: it is on and has a host.</summary>
    public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(Host);
}
