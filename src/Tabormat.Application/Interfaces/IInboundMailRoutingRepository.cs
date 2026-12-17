namespace Tabormat.Application.Interfaces;

/// <summary>An application of a camp that has not been deleted, and the camp it belongs to.</summary>
public sealed record InboundApplicationRef(Guid ApplicationId, Guid CampId);

/// <summary>What the e-mails of the platform that the headers of a message name say about where the message belongs.</summary>
/// <param name="Applications">The applications they were sent about; an answer from the mailbox names the one the message it answered is assigned to now.</param>
/// <param name="HasAnswer">
/// One of them is an answer from the mailbox. It decides even when it names no application: the organizer may have taken the answered message away from one, and an older e-mail of the chain must not
/// bring the next message back to it.
/// </param>
public sealed record InboundSentMessages(IReadOnlyList<InboundApplicationRef> Applications, bool HasAnswer);

/// <summary>A message of the organizer's mail that the headers of another one name, by one of its identifiers, and its thread.</summary>
/// <param name="MessageId">The <c>Message-ID</c> of a received message.</param>
/// <param name="EmailMessageId">The identifier of an e-mail the platform sent (an answer from the mailbox, an e-mail about an application).</param>
/// <param name="ProviderMessageId">The identifier Amazon SES gave such an e-mail instead.</param>
/// <param name="ThreadKey">Its thread.</param>
public sealed record KnownThreadMessage(string? MessageId, Guid? EmailMessageId, string? ProviderMessageId, Guid ThreadKey);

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
    /// about several applications (a bulk e-mail) is one message, so one identifier can name several applications. An answer sent from the mailbox
    /// (<c>InboundEmailReply.EmailMessageId</c>) names the application the message it answered is assigned to now, not the one its history was written to: the
    /// organizer may have assigned, moved or unassigned the message since. It does so only when it went to the e-mail of the parent's account; an answer to any other address (the sender chose it, D-121) names none.
    /// </summary>
    Task<InboundSentMessages> FindApplicationsBySentMessagesAsync(
        Guid organizerId,
        IReadOnlyCollection<Guid> emailMessageIds,
        IReadOnlyCollection<string> providerMessageIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The messages of the organizer's mail that the identifiers name, with their threads: those of the mailbox by <paramref name="messageIds"/>, the answers sent from it and the e-mails about
    /// his applications by <paramref name="emailMessageIds"/> and <paramref name="providerMessageIds"/>. A message of another organizer is never among them.
    /// </summary>
    Task<IReadOnlyList<KnownThreadMessage>> FindThreadsAsync(
        Guid organizerId,
        IReadOnlyCollection<string> messageIds,
        IReadOnlyCollection<Guid> emailMessageIds,
        IReadOnlyCollection<string> providerMessageIds,
        CancellationToken cancellationToken = default);

    /// <summary>The camps of the list that belong to the organizer and are not deleted (manual assignment of a message).</summary>
    Task<IReadOnlySet<Guid>> FindLiveCampIdsAsync(
        Guid organizerId, IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default);
}
