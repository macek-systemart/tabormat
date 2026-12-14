using MailKit.Security;

namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// How a connection to a mail server is secured, one rule for every server the platform talks to (the SMTP server of the instance, the organizer's
/// own SMTP and mailbox): TLS from the first byte, otherwise STARTTLS that is required, so a server that does not offer it gets neither a password
/// nor an e-mail in plain text. Only a local stack (Development, E2E, the integration tests: Mailpit and GreenMail have no TLS) lets a server without
/// STARTTLS through; what counts as local is the caller's switch (the environment for the instance, <c>MailSecurity:AllowPrivateHosts</c> for the
/// organizer's servers, which only a local environment may turn on).
/// </summary>
public static class MailTransportSecurity
{
    public static SecureSocketOptions Of(bool implicitTls, bool allowWithoutTls) =>
        implicitTls ? SecureSocketOptions.SslOnConnect
        : allowWithoutTls ? SecureSocketOptions.StartTlsWhenAvailable
        : SecureSocketOptions.StartTls;
}
