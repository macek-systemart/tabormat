using Tabormat.Application.Security;

namespace Tabormat.Infrastructure.Demo;

/// <summary>
/// The guard of the mail servers on the public demo: it lets no host through. Every connection to a server an organizer names (the own SMTP, the test of it,
/// the mailbox over IMAP or POP3, the SMTP of the first-run setup) asks <see cref="IExternalMailHostPolicy"/> first, so this one place keeps the demo from
/// sending a request to an address a visitor typed (SSRF from a server that runs other services too). The endpoints that would save or test such a server
/// are <c>[DemoBlocked]</c> as well; this is the layer under them. The refusal is <see cref="MailHostRejection.Demo"/>, whose Czech words the services take
/// from <c>MailHostRejectionTexts</c>.
/// </summary>
public sealed class DemoExternalMailHostPolicy : IExternalMailHostPolicy
{
    public bool IsRelaxed => false;

    public Task<ValidatedMailEndpoint> ValidateAsync(string host, int port, MailProtocol protocol, CancellationToken cancellationToken = default) =>
        Task.FromException<ValidatedMailEndpoint>(new MailHostNotAllowedException(MailHostRejection.Demo));
}
