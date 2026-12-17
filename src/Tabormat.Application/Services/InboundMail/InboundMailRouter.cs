using Tabormat.Application.Interfaces;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>Where a stored inbound message goes in the mailbox of its organizer.</summary>
/// <param name="CampId">The camp the message belongs to; null when it is not about one camp.</param>
/// <param name="ApplicationId">The application it is assigned to; null when it is about no single application.</param>
/// <param name="Source">How the application was found (<see cref="InboundAssignmentSource.None"/> without one; the camp is never a source of its own).</param>
public sealed record InboundRouting(Guid? CampId, Guid? ApplicationId, InboundAssignmentSource Source);

/// <summary>
/// Assigns a stored inbound message to a camp and an application (D-096). The organizer is already known (the message was downloaded
/// from the mailbox of one organizer, <c>InboundMessage.OrganizerId</c>), so everything here only narrows it down within that organizer's
/// data, and every lookup is bound to the organizer: an identifier of someone else's application finds nothing.
/// The application comes from the thread: the identifier of an e-mail the platform sent is <c>ApplicationEmailLog.EmailMessageId</c>.
/// The e-mails of <c>In-Reply-To</c> first, then those of <c>References</c> one by one, the newest first; the first one that names an
/// application of the organizer decides, and an answer from the mailbox decides even when it names none (the message it answered was
/// taken away from its application). What was found must be one application to be assigned. An e-mail to a parent about several
/// applications (a bulk e-mail) names several: when they are of one camp, the message gets only that camp; of several camps, nothing.
/// A match of the sender with a parent is not looked at here: the sender can be forged, so that is only a suggestion E3 shows to the
/// organizer.
/// </summary>
public sealed class InboundMailRouter
{
    private readonly IInboundMailRoutingRepository _repository;

    public InboundMailRouter(IInboundMailRoutingRepository repository)
    {
        _repository = repository;
    }

    /// <param name="organizerId">The organizer whose mailbox the message is in.</param>
    /// <param name="inReplyToIds">The identifiers of <c>In-Reply-To</c>.</param>
    /// <param name="referenceIds">The identifiers of <c>References</c>, the newest first.</param>
    public async Task<InboundRouting> RouteAsync(
        Guid organizerId,
        IReadOnlyList<string> inReplyToIds,
        IReadOnlyList<string> referenceIds,
        CancellationToken cancellationToken = default)
    {
        foreach (var group in ThreadGroups(inReplyToIds, referenceIds))
        {
            var byThread = await _repository.FindApplicationsBySentMessagesAsync(
                organizerId, group.EmailMessageIds, group.ProviderMessageIds, cancellationToken);
            if (byThread.Applications.Count > 0 || byThread.HasAnswer)
            {
                // The closest e-mail of ours that names an application decides, even when that is ambiguous: an older message of
                // the chain must not give the answer the closer one could not. An answer from the mailbox decides always, also that
                // the message belongs to no application.
                return Decide(byThread.Applications);
            }
        }

        return Unassigned;
    }

    private static readonly InboundRouting Unassigned = new(null, null, InboundAssignmentSource.None);

    /// <summary>How many e-mails of the platform from <c>References</c> are looked up at most (a chain of a long thread names them all).</summary>
    public const int MaxThreadLookups = 10;

    // The e-mails of ours a message of the thread can name: by the GUID of our own Message-ID, or, when the mail went through Amazon SES (which
    // replaces the Message-ID), by the identifier SES gave back (ApplicationEmailLog.ProviderMessageId).
    private sealed record ThreadLookup(IReadOnlyCollection<Guid> EmailMessageIds, IReadOnlyCollection<string> ProviderMessageIds);

    // The identifiers that are ours, grouped by how close they are to the message: the e-mails it answers (In-Reply-To) together,
    // then those of the chain one by one, the newest first.
    private static IEnumerable<ThreadLookup> ThreadGroups(IReadOnlyList<string> inReplyToIds, IReadOnlyList<string> referenceIds)
    {
        var parents = Lookup(inReplyToIds);
        if (parents is not null)
        {
            yield return parents;
        }

        var answered = inReplyToIds.ToHashSet(StringComparer.Ordinal);
        foreach (var id in referenceIds.Where(id => !answered.Contains(id)).Select(id => Lookup([id])).OfType<ThreadLookup>().Take(MaxThreadLookups))
        {
            yield return id;
        }
    }

    private static ThreadLookup? Lookup(IReadOnlyList<string> ids)
    {
        var guids = ids.Select(InboundMessageIds.SentMessageGuid).OfType<Guid>().Distinct().ToList();
        var providerIds = ids.Select(InboundMessageIds.ProviderMessageId).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return guids.Count == 0 && providerIds.Count == 0 ? null : new ThreadLookup(guids, providerIds);
    }

    private static InboundRouting Decide(IEnumerable<InboundApplicationRef> found)
    {
        var applications = found.DistinctBy(application => application.ApplicationId).ToList();

        if (applications.Count == 1)
        {
            return new InboundRouting(applications[0].CampId, applications[0].ApplicationId, InboundAssignmentSource.Thread);
        }

        var camps = applications.Select(application => application.CampId).Distinct().ToList();
        return camps.Count == 1 ? new InboundRouting(camps[0], null, InboundAssignmentSource.None) : Unassigned;
    }
}
