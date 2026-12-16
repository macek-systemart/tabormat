using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// Finds the thread a received message belongs to (<see cref="InboundEmail.ThreadKey"/>), only from the headers of the message and only within the organizer whose mailbox
/// it is in:
/// <list type="number">
/// <item>the thread of the nearest message of the organizer it names, <c>In-Reply-To</c> first, then <c>References</c> from the newest: a message of the mailbox, an answer sent from it or
/// an e-mail about an application;</item>
/// <item>otherwise the key of the oldest identifier it names, so that two answers to a message the mailbox never got meet;</item>
/// <item>otherwise the key of its own <c>Message-ID</c>, which its answers will name;</item>
/// <item>otherwise (a message without any identifier) its own id: it stands alone.</item>
/// </list>
/// A message that names two threads joins the nearer one and never connects them: no key of a stored message is ever changed. The subject and the sender decide nothing here (both are free text
/// of the sender), and neither does the thread decide the application (<see cref="InboundMailRouter"/>).
/// </summary>
public sealed class MailThreadResolver(IInboundMailRoutingRepository repository)
{
    /// <param name="email">
    /// The message as it goes into the mailbox: its headers as they are stored, so the thread can be told again from the row. Its <c>MessageIdHeader</c> is null also when the identifier was taken
    /// from it because another message of the mailbox has the same one: it must not join that message by it.
    /// </param>
    public async Task<Guid> ResolveAsync(InboundEmail email, CancellationToken cancellationToken = default)
    {
        var inReplyToIds = InboundMessageIds.ExtractAll(email.InReplyTo);
        var referenceIds = InboundMessageIds.ExtractAll(email.References);
        List<string> named = [.. inReplyToIds.Concat(referenceIds.Reverse()).Distinct(StringComparer.Ordinal)];
        if (named.Count > 0)
        {
            var known = await repository.FindThreadsAsync(
                email.OrganizerId,
                named,
                [.. named.Select(InboundMessageIds.SentMessageGuid).OfType<Guid>().Distinct()],
                [.. named.Select(InboundMessageIds.ProviderMessageId).OfType<string>().Distinct(StringComparer.Ordinal)],
                cancellationToken);
            foreach (var id in named)
            {
                if (ThreadOf(id, known) is { } thread)
                {
                    return thread;
                }
            }

            return MailThreadKey.Of(referenceIds.Count > 0 ? referenceIds[0] : inReplyToIds[0]);
        }

        return email.MessageIdHeader is { } messageId ? MailThreadKey.Of(messageId) : email.Id;
    }

    private static Guid? ThreadOf(string id, IReadOnlyList<KnownThreadMessage> known)
    {
        var sent = InboundMessageIds.SentMessageGuid(id);
        var provider = InboundMessageIds.ProviderMessageId(id);
        return known.FirstOrDefault(message =>
            string.Equals(message.MessageId, id, StringComparison.Ordinal)
            || (sent is not null && message.EmailMessageId == sent)
            || (provider is not null && string.Equals(message.ProviderMessageId, provider, StringComparison.Ordinal)))?.ThreadKey;
    }
}
