using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.MailSending;

/// <summary>Where one e-mail goes: through an organizer's own SMTP server (<see cref="Transport"/>) or through the one of the instance.</summary>
public readonly record struct MailRoute(EmailRoute Kind, EmailTransport? Transport = null, Guid? OrganizerId = null);

/// <summary>
/// Decides the SMTP server of an e-mail at the moment it is sent (D-095, D-097), from the mail settings as they are then; one instance (one scope,
/// one round of the dispatcher) remembers what it read. The rules, in this order:
/// <list type="number">
/// <item>An e-mail of an organizer goes through the own SMTP server of that organizer when it is in use (chosen, verified, the instance can read the password).</item>
/// <item>A system e-mail (no organizer: the registration code, the reset of a password) goes through the own SMTP server of the organizer of the
/// instance, only when the instance is closed (<c>Instance:AllowMultipleOrganizers</c> off: the owner of the instance created the organizer in the setup
/// with the setup token), has exactly one organizer and that organizer has it in use. On an instance that lets anybody register an organizer the only
/// organizer may be the first stranger who came, and the reset links and the codes of everybody else would reach a server he controls (a takeover of
/// the accounts); there, and with several organizers, a system e-mail never leaves through the server of an organizer.</item>
/// <item>Otherwise through the SMTP server of the instance (<c>Smtp__*</c>), when it has one.</item>
/// <item>Otherwise there is no route: the e-mail waits for the mail to be set up and is not dropped.</item>
/// </list>
/// There is no fallback from the own server to another one: when the organizer's server fails the e-mail fails (and is tried again), it does not
/// leave through a server the organizer did not choose.
/// </summary>
public interface IMailRouteResolver
{
    /// <summary>The instance has an SMTP server of its own.</summary>
    bool InstanceConfigured { get; }

    /// <summary>The route of an e-mail of <paramref name="organizerId"/> (null = a system e-mail); null = no route.</summary>
    Task<MailRoute?> ResolveAsync(Guid? organizerId, CancellationToken cancellationToken);

    /// <summary>The organizers whose own SMTP server is in use.</summary>
    Task<IReadOnlyList<Guid>> OrganizersWithOwnSmtpAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The organizer whose own SMTP server a system e-mail goes through: the only organizer of a closed instance (<c>AllowMultipleOrganizers</c> off), when
    /// they have one in use; null = none (an instance open to registrations never trusts an organizer with the account mail of others).
    /// </summary>
    Task<Guid?> SystemMailOrganizerAsync(CancellationToken cancellationToken);
}

/// <inheritdoc cref="IMailRouteResolver"/>
public sealed class MailRouteResolver(
    TabormatDbContext db,
    ISecretProtector secrets,
    IOptions<SmtpSettings> instanceSmtp,
    IOptions<InstanceSettings> instance) : IMailRouteResolver
{
    private readonly Dictionary<Guid, EmailTransport?> _ownByOrganizer = [];
    private List<(Guid OrganizerId, EmailTransport Transport)>? _allOwn;
    private int? _organizerCount;

    public bool InstanceConfigured => instanceSmtp.Value.IsConfigured;

    public async Task<MailRoute?> ResolveAsync(Guid? organizerId, CancellationToken cancellationToken)
    {
        if (organizerId is { } id)
        {
            if (await OwnTransportAsync(id, cancellationToken) is { } transport)
            {
                return new MailRoute(EmailRoute.OwnSmtp, transport, id);
            }
        }
        else if (await SystemMailOrganizerAsync(cancellationToken) is { } sole)
        {
            return new MailRoute(EmailRoute.OwnSmtp, _ownByOrganizer[sole], sole);
        }

        return InstanceConfigured ? new MailRoute(EmailRoute.Instance) : null;
    }

    public async Task<IReadOnlyList<Guid>> OrganizersWithOwnSmtpAsync(CancellationToken cancellationToken) =>
        (await AllOwnAsync(cancellationToken)).Select(o => o.OrganizerId).ToList();

    public async Task<Guid?> SystemMailOrganizerAsync(CancellationToken cancellationToken)
    {
        if (instance.Value.AllowMultipleOrganizers)
        {
            return null;
        }

        var all = await AllOwnAsync(cancellationToken);
        if (all.Count != 1)
        {
            return null;
        }

        _organizerCount ??= await db.Organizers.CountAsync(cancellationToken);
        return _organizerCount == 1 ? all[0].OrganizerId : null;
    }

    private async Task<EmailTransport?> OwnTransportAsync(Guid organizerId, CancellationToken cancellationToken)
    {
        // Without the key for the passwords no password can be read, so no own server is usable.
        if (!secrets.IsConfigured)
        {
            return null;
        }

        if (!_ownByOrganizer.TryGetValue(organizerId, out var transport))
        {
            var row = await db.OrganizerMailSettings.AsNoTracking()
                .Where(s => s.OrganizerId == organizerId && s.VerifiedAt != null)
                .Select(s => new { Settings = s, s.Organizer.OrganizationName })
                .FirstOrDefaultAsync(cancellationToken);
            transport = row is null ? null : OrganizerMailSettingsRules.ToTransport(row.Settings, row.OrganizationName);
            _ownByOrganizer[organizerId] = transport;
        }

        return transport;
    }

    private async Task<List<(Guid OrganizerId, EmailTransport Transport)>> AllOwnAsync(CancellationToken cancellationToken)
    {
        if (_allOwn is not null)
        {
            return _allOwn;
        }

        var all = new List<(Guid, EmailTransport)>();
        if (secrets.IsConfigured)
        {
            var rows = await db.OrganizerMailSettings.AsNoTracking()
                .Where(s => s.VerifiedAt != null)
                .Select(s => new { Settings = s, s.Organizer.OrganizationName })
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                if (OrganizerMailSettingsRules.ToTransport(row.Settings, row.OrganizationName) is { } transport)
                {
                    all.Add((row.Settings.OrganizerId, transport));
                    _ownByOrganizer[row.Settings.OrganizerId] = transport;
                }
            }
        }

        return _allOwn = all;
    }
}
