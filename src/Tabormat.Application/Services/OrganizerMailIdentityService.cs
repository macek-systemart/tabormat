using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IOrganizerMailIdentityService"/>
public class OrganizerMailIdentityService : IOrganizerMailIdentityService
{
    /// <summary>Longest display name of the sender; the rest of a long organizer name is cut off.</summary>
    public const int MaxFromNameLength = 120;

    private readonly IOrganizerMailSettingsRepository _mailSettings;

    // The mail settings per organizer: a bulk status change builds one identity per application of one camp (null = the organizer has none).
    private readonly Dictionary<Guid, OrganizerMailSettings?> _organizerSettings = new();

    public OrganizerMailIdentityService(IOrganizerMailSettingsRepository mailSettings)
    {
        _mailSettings = mailSettings;
    }

    public async Task<OrganizerMailIdentity> GetAsync(Camp? camp, CancellationToken cancellationToken = default)
    {
        var organizer = camp?.Organizer;
        return organizer is null ? new OrganizerMailIdentity(null, null) : await GetForOrganizerAsync(organizer, cancellationToken);
    }

    public async Task<OrganizerMailIdentity> GetForOrganizerAsync(Organizer organizer, CancellationToken cancellationToken = default)
    {
        if (!_organizerSettings.TryGetValue(organizer.Id, out var mailSettings))
        {
            mailSettings = await _mailSettings.GetReadOnlyByOrganizerIdAsync(organizer.Id, cancellationToken);
            _organizerSettings[organizer.Id] = mailSettings;
        }

        // The contact e-mail of the organizer as Reply-To; the own SMTP server is not decided here: the e-mail carries the organizer
        // (OrganizerMailIdentity.OrganizerId) and the dispatcher takes the server from the mail settings when it sends, so an e-mail that waits or is
        // tried again goes through the server as the organizer has set it by then.
        var identity = new OrganizerMailIdentity(organizer.ContactEmail, organizer.OrganizationName) { OrganizerId = organizer.Id };
        if (mailSettings?.ReplyMode == MailReplyMode.OwnMailbox)
        {
            var mailbox = string.IsNullOrWhiteSpace(mailSettings.OwnFromEmail) ? organizer.ContactEmail : mailSettings.OwnFromEmail.Trim();
            identity = identity with { ReplyTo = mailbox };
        }

        return identity;
    }

    internal static string? CutOff(string? name)
    {
        var trimmed = name?.Trim();
        return trimmed is { Length: > MaxFromNameLength } ? trimmed[..MaxFromNameLength].TrimEnd() : trimmed;
    }
}
