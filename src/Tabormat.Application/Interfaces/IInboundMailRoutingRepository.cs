namespace Tabormat.Application.Interfaces;

/// <summary>An application of a camp that has not been deleted, and the camp it belongs to.</summary>
public sealed record InboundApplicationRef(Guid ApplicationId, Guid CampId);

/// <summary>
/// The lookup with which a stored inbound message is assigned to a camp and an application (E2c, D-096). It is bound to
/// the organizer whose mailbox the message is in: whatever an identifier names, it is not found, so a message
/// can never be assigned to the data of another organizer. A camp that is deleted (soft) is not found either.
/// </summary>
public interface IInboundMailRoutingRepository
{
    /// <summary>
    /// The applications of the organizer that an e-mail of the platform was sent about: <c>ApplicationEmailLog.EmailMessageId</c>
    /// is one of <paramref name="emailMessageIds"/> or <c>ApplicationEmailLog.ProviderMessageId</c> is one of
    /// <paramref name="providerMessageIds"/> (the identifier Amazon SES gave back, which replaces our <c>Message-ID</c>). An e-mail to a parent
    /// about several applications (a bulk e-mail) is one message, so one identifier can name several applications.
    /// </summary>
    Task<IReadOnlyList<InboundApplicationRef>> FindApplicationsBySentMessagesAsync(
        Guid organizerId,
        IReadOnlyCollection<Guid> emailMessageIds,
        IReadOnlyCollection<string> providerMessageIds,
        CancellationToken cancellationToken = default);

    /// <summary>The camps of the list that belong to the organizer and are not deleted (manual assignment of a message).</summary>
    Task<IReadOnlySet<Guid>> FindLiveCampIdsAsync(
        Guid organizerId, IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default);
}
