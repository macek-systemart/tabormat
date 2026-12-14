namespace Tabormat.Infrastructure.MailSending;

/// <summary>Which way an e-mail left the API.</summary>
public enum EmailRoute
{
    /// <summary>The SMTP server of the instance (<c>Smtp__*</c>).</summary>
    Instance,

    /// <summary>The organizer's own SMTP server.</summary>
    OwnSmtp,

    /// <summary>Nowhere: the public demo (<c>Demo:Enabled</c>) kept a copy for its page „Odeslaná pošta (ukázka)“ and sent nothing (<c>DemoEmailSender</c>).</summary>
    Demo
}

/// <summary>What <see cref="IEmailSender.SendAsync"/> did: the route and the id the SMTP server answered with.</summary>
public readonly record struct EmailSendResult(EmailRoute Route, string? ProviderMessageId = null);
