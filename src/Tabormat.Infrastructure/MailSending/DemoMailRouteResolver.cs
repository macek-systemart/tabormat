namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// The route of every e-mail of the public demo (<c>Demo:Enabled</c>, in place of <see cref="MailRouteResolver"/>): <see cref="EmailRoute.Demo"/>, to
/// <see cref="DemoEmailSender"/>, which keeps a copy and sends nothing. The demo counts as an instance with a way out, so the outbox never parks an e-mail
/// as waiting for the mail to be set up (<c>AwaitsMailSetup</c>) and releases what waits; no organizer's own server is ever read or used.
/// </summary>
public sealed class DemoMailRouteResolver : IMailRouteResolver
{
    public bool InstanceConfigured => true;

    public Task<MailRoute?> ResolveAsync(Guid? organizerId, CancellationToken cancellationToken) =>
        Task.FromResult<MailRoute?>(new MailRoute(EmailRoute.Demo, Transport: null, organizerId));

    public Task<IReadOnlyList<Guid>> OrganizersWithOwnSmtpAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>([]);

    public Task<Guid?> SystemMailOrganizerAsync(CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
}
