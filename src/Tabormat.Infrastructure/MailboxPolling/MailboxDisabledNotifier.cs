using Microsoft.Extensions.DependencyInjection;
using Tabormat.Application.Interfaces;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>Tells the organizer that the platform switched the download of his mailbox off (B-265, D-103); the runner of the rounds is a singleton, the notification is not.</summary>
internal interface IMailboxDisabledNotifier
{
    Task<MailboxDisabledNotificationOutcome> NotifyAsync(Guid organizerId, string category, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IMailboxDisabledNotifier"/>
internal sealed class ScopedMailboxDisabledNotifier : IMailboxDisabledNotifier
{
    private readonly IServiceScopeFactory _scopes;

    public ScopedMailboxDisabledNotifier(IServiceScopeFactory scopes)
    {
        _scopes = scopes;
    }

    public async Task<MailboxDisabledNotificationOutcome> NotifyAsync(Guid organizerId, string category, CancellationToken cancellationToken)
    {
        using var scope = _scopes.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IMailboxDisabledNotificationService>();
        return await service.NotifyDisabledAsync(organizerId, category, cancellationToken);
    }
}
