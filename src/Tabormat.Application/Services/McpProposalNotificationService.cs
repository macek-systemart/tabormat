using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IMcpProposalNotificationService"/>
public class McpProposalNotificationService(
    IMcpProposalRepository proposals, IUserRepository users, IEmailTemplateRenderer renderer, IEmailQueueService emailQueue, TimeProvider time) : IMcpProposalNotificationService
{
    /// <summary>The system template of the notification (an account e-mail, not editable per camp).</summary>
    public const string TemplateCode = "mcp_proposal_created";

    /// <summary>The value of the header <c>X-Tabormat-Notification</c>: the mailbox guard drops what carries it (D-096).</summary>
    public const string NotificationKind = "mcp-proposal";

    /// <summary>One e-mail covers the proposals made within this time.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private const string FallbackSubject = "Tabormat – AI asistent navrhla změnu";

    public async Task<bool> NotifyAsync(McpProposal proposal, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (!await proposals.TryClaimNotificationAsync(proposal.UserId, proposal.Id, now, Window, cancellationToken))
        {
            return false;
        }

        var user = await users.GetByIdAsync(proposal.UserId, cancellationToken);
        var to = user?.Email?.Trim();
        // The address of an erased account is one of a domain that does not exist.
        if (string.IsNullOrEmpty(to) || to.Any(char.IsControl) || AnonymizedAccount.IsUndeliverable(to))
        {
            return false;
        }

        var pending = (await proposals.CountPendingAsync(proposal.UserId, cancellationToken)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var url = renderer.BuildAiAssistantUrl();

        // The e-mail carries no word of the proposal: the name of the application and the number of the proposals that wait (the name is the one the user saw when connecting it).
        var (rendered, _, status) = await renderer.RenderAsync(TemplateCode, Guid.Empty, new Dictionary<string, string>
        {
            ["clientName"] = proposal.ClientName,
            ["pendingCount"] = pending,
            ["proposalsUrl"] = url
        }, cancellationToken);

        return await emailQueue.PublishEmailAsync(new EmailMessage
        {
            TemplateCode = TemplateCode,
            To = to,
            ToName = to,
            Subject = status == 200 && rendered is not null ? rendered.Subject : FallbackSubject,
            Body = status == 200 && rendered is not null
                ? rendered.Body
                : EmailHtml.TextToHtml(
                    $"AI aplikace {proposal.ClientName} navrhla změnu v Tabormatu. Návrhů, které čekají na vaše rozhodnutí: {pending}. "
                    + $"Nic se nezměnilo, dokud návrh sami nepoužijete: {url}"),
            Priority = 1,
            Headers = new Dictionary<string, string>
            {
                ["Auto-Submitted"] = "auto-generated",
                [InboundMailRules.NotificationHeader] = NotificationKind
            }
        }, cancellationToken);
    }
}
