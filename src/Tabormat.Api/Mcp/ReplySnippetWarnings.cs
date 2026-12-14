using Tabormat.Api.Mcp.Proposals;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The warnings of the quick replies that an AI application wrote (D-125, C3 of the independent review of W7): the same guard that judges the text of a proposal and of the draft of a reply, so a reply
/// that names a bank account or an address that is not the organizer's is not less visible than the same text in a draft. A reply that a person saved carries none (he read it, and it is his), so the
/// mark of an assistant decides. The warnings are worked out when the list or the change is read and are not stored: the organizer's data (his account, his web) may change in the meantime.
/// </summary>
public sealed class ReplySnippetWarnings(McpTextAllowanceProvider allowances, McpProposalTextChecker checker)
{
    /// <summary>The warnings of <paramref name="text"/> as the organizer <paramref name="organizerId"/> would be told of it in a plain text.</summary>
    public async Task<List<McpProposalWarning>> OfAsync(string text, Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var allowance = await allowances.ForOrganizerAsync(organizerId, userId, cancellationToken);
        return [.. checker.Check("body", text, null, false, allowance, allowances.ApiHosts())];
    }

    /// <summary>Fills in <see cref="ReplySnippetResponse.Warnings"/> of the replies an assistant wrote; the replies of a person are left as they are.</summary>
    public async Task FillAsync(IEnumerable<ReplySnippetResponse> snippets, Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        foreach (var snippet in snippets.Where(s => s.AiClientName is not null))
        {
            snippet.Warnings = await OfAsync(snippet.Body, organizerId, userId, isAdmin, cancellationToken);
        }
    }
}
