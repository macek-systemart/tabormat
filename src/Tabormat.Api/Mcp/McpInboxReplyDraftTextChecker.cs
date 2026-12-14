using Tabormat.Application.Interfaces;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The text of a draft of a reply that an AI assistant wrote, judged by the guard of the texts of the assistant (D-120, third correction round): the mailbox shows what it finds above "Odeslat
/// odpověď". The draft is saved whatever it says (a person reads it first); this is the reading. What the organizer owns (his web, his accounts, his addresses) is allowed, like for a tool
/// that writes, so a draft that names only those has no warning. The styling of a text is no warning: a draft is plain text, a tag in it is shown as it is written. Every warning is decided
/// on its own, so one never hides another: a signed link of the platform and a foreign address in one draft are two warnings.
/// </summary>
public sealed class McpInboxReplyDraftTextChecker(McpTextAllowanceProvider allowances) : IInboxReplyDraftTextChecker
{
    public async Task<IReadOnlyList<InboxReplyDraftWarning>> CheckAsync(
        Guid organizerId, Guid userId, bool isAdmin, string body, CancellationToken cancellationToken = default)
    {
        var allowance = await allowances.ForOrganizerAsync(organizerId, userId, cancellationToken);
        var warnings = new HashSet<InboxReplyDraftWarning>();
        foreach (var problem in McpOutboundTextGuard.ProblemsOf(body, allowance))
        {
            switch (problem)
            {
                case McpTextProblem.HiddenCharacter:
                    warnings.Add(InboxReplyDraftWarning.HiddenCharacter);
                    break;
                case McpTextProblem.BirthNumber:
                    warnings.Add(InboxReplyDraftWarning.BirthNumber);
                    break;
                case McpTextProblem.ForeignAccount:
                    warnings.Add(InboxReplyDraftWarning.ForeignAccount);
                    break;
            }
        }

        // Links are not read from the problem of the guard (it is one problem for a signed link and for a foreign address): each has its own signal.
        if (McpOutboundTextGuard.ContainsSignedLink(body))
        {
            warnings.Add(InboxReplyDraftWarning.SignedLink);
        }

        if (McpOutboundTextGuard.HasForeignAddress(body, allowance, allowances.ApiHosts()))
        {
            warnings.Add(InboxReplyDraftWarning.ForeignLink);
        }

        return [.. warnings.Order()];
    }
}
