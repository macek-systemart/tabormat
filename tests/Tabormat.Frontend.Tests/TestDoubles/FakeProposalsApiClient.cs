using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// The calls of the proposals of AI assistants and of the information for parents (D-123): <c>GET api/camps/{id}/parent-info</c> answers <see cref="ParentInfo"/> (or throws
/// <see cref="GetException"/>), <c>PUT</c> records the request and stores its text, <c>GET api/mcp/proposals</c> answers the pending <see cref="Proposals"/> that match the filter,
/// "apply" and "discard" record the id and take the proposal away (or throw <see cref="ApplyException"/> and <see cref="DiscardException"/>).
/// </summary>
public class FakeProposalsApiClient : FakeTabormatApiClientBase
{
    public CampParentInfoResponse ParentInfo { get; set; } = new() { CampId = Guid.NewGuid(), CampName = "Letní tábor", CanEdit = true };

    public Exception? GetException { get; set; }

    public Exception? SaveException { get; set; }

    public List<UpdateCampParentInfoRequest> Saves { get; } = [];

    public int GetCalls { get; private set; }
    public List<(Guid CampId, Guid AttachmentId)> DeletedAttachments { get; } = [];

    public override Task<CampParentInfoAttachmentResponse> UploadParentInfoAttachmentAsync(Guid campId, FileParameter? file = null, CancellationToken cancellationToken = default)
    {
        var attachment = new CampParentInfoAttachmentResponse { Id = Guid.NewGuid(), FileName = file!.FileName!, Size = file.Data.Length };
        ParentInfo.Attachments.Add(attachment);
        return Task.FromResult(attachment);
    }

    public override Task DeleteParentInfoAttachmentAsync(Guid campId, Guid attachmentId, CancellationToken cancellationToken = default)
    {
        DeletedAttachments.Add((campId, attachmentId));
        ParentInfo.Attachments.RemoveAll(f => f.Id == attachmentId);
        return Task.CompletedTask;
    }

    public List<McpProposalResponse> Proposals { get; } = [];

    public Exception? ListException { get; set; }

    public Exception? ApplyException { get; set; }

    public Exception? DiscardException { get; set; }

    /// <summary>The recipients of the card of a draft of a bulk e-mail (D-126), and what one of them would read; the card calls both to show the preview.</summary>
    public BulkEmailRecipientsResponse Recipients { get; set; } = new();

    public List<BulkEmailPreviewRequest> PreviewCalls { get; } = [];

    /// <summary>The filter of every list call: the kind and the target.</summary>
    public List<(string? Kind, Guid? TargetId)> Lists { get; } = [];

    public List<(Guid Id, bool ConfirmChanged)> Applied { get; } = [];

    public List<Guid> Discarded { get; } = [];

    /// <summary>What "Použít" does besides taking the proposal away: a test sets the text the proposal made.</summary>
    public Action<McpProposalResponse>? OnApply { get; set; }

    public static McpProposalResponse Proposal(
        string kind = "camp_parent_info", string title = "Informace pro rodiče", string? targetName = "Letní tábor", Guid? targetId = null, string? before = null,
        string? after = "<p>Nový text.</p>", bool isHtml = true, bool changed = false)
    {
        var proposal = new McpProposalResponse
        {
            Id = Guid.NewGuid(),
            Kind = kind,
            Title = title,
            ClientName = "Claude",
            TargetType = "Camp",
            TargetId = targetId ?? Guid.NewGuid(),
            TargetName = targetName,
            Status = McpProposalStatus.Pending,
            CreatedAt = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc),
            ChangedSinceProposal = changed,
            Link = "/organizer/camps/x/edit",
        };
        proposal.Changes.Add(new McpProposalChange { Field = "html", Label = "Text", Before = before, After = after, IsHtml = isHtml });
        return proposal;
    }

    public override Task<CampParentInfoResponse> GetParentInfoAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        GetCalls++;
        return GetException is null ? Task.FromResult(ParentInfo) : Task.FromException<CampParentInfoResponse>(GetException);
    }

    public override Task<CampParentInfoResponse> UpdateParentInfoAsync(Guid campId, UpdateCampParentInfoRequest body, CancellationToken cancellationToken = default)
    {
        if (SaveException is not null)
        {
            return Task.FromException<CampParentInfoResponse>(SaveException);
        }

        Saves.Add(body);
        ParentInfo.Html = string.IsNullOrWhiteSpace(body.Html) ? null : body.Html;
        return Task.FromResult(ParentInfo);
    }

    public override Task<BulkEmailRecipientsResponse> ListBulkEmailRecipientsAsync(Guid campId, BulkEmailRecipientsRequest body, CancellationToken cancellationToken = default) =>
        Task.FromResult(Recipients);

    public override Task<BulkEmailPreviewResponse> PreviewBulkEmailAsync(Guid campId, BulkEmailPreviewRequest body, CancellationToken cancellationToken = default)
    {
        PreviewCalls.Add(body);
        return Task.FromResult(new BulkEmailPreviewResponse { Subject = body.Subject.Replace("{{childName}}", "Anička", StringComparison.Ordinal), Body = body.Body.Replace("{{childName}}", "Anička", StringComparison.Ordinal) });
    }

    /// <summary>The draft of a bulk e-mail of an AI assistant: the applications, the subject and the text with variables; the server says how many e-mails it would send.</summary>
    public static McpProposalResponse BulkDraft(Guid campId, IReadOnlyList<Guid> applicationIds, string subject = "Co chybí: {{childName}}", string body = "Dobrý den, chybí: {{missingItems}}", int? recipientCount = 2)
    {
        var proposal = Proposal(kind: "bulk_email", title: "Koncept hromadného e-mailu", targetId: campId, after: null);
        proposal.Changes.Clear();
        proposal.RecipientCount = recipientCount;
        proposal.Changes.Add(new McpProposalChange { Field = "applicationIds", Label = "Přihlášky", After = applicationIds.Count.ToString(), Ids = [.. applicationIds] });
        proposal.Changes.Add(new McpProposalChange { Field = "subject", Label = "Předmět", After = subject });
        proposal.Changes.Add(new McpProposalChange { Field = "body", Label = "Text e-mailu", After = body });
        return proposal;
    }

    public override Task<ICollection<McpProposalResponse>> ListMcpProposalsAsync(
        McpProposalStatus? status = null, string kind = null!, Guid? targetId = null, CancellationToken cancellationToken = default)
    {
        Lists.Add((kind, targetId));
        if (ListException is not null)
        {
            return Task.FromException<ICollection<McpProposalResponse>>(ListException);
        }

        ICollection<McpProposalResponse> matching = Proposals
            .Where(p => p.Status == (status ?? McpProposalStatus.Pending) && (kind is null || p.Kind == kind) && (targetId is null || p.TargetId == targetId))
            .ToList();
        return Task.FromResult(matching);
    }

    public override Task<McpProposalResponse> GetMcpProposalAsync(Guid proposalId, CancellationToken cancellationToken = default)
    {
        var proposal = Proposals.FirstOrDefault(p => p.Id == proposalId);
        return proposal is null ? Task.FromException<McpProposalResponse>(ApiErrorResponses.ServiceError(404, "Návrh neexistuje.")) : Task.FromResult(proposal);
    }

    public override Task<ApplyMcpProposalResponse> ApplyMcpProposalAsync(Guid proposalId, ApplyMcpProposalRequest body, CancellationToken cancellationToken = default)
    {
        if (ApplyException is not null)
        {
            return Task.FromException<ApplyMcpProposalResponse>(ApplyException);
        }

        var proposal = Proposals.First(p => p.Id == proposalId);
        Applied.Add((proposalId, body.ConfirmChanged));
        Proposals.Remove(proposal);
        OnApply?.Invoke(proposal);
        return Task.FromResult(new ApplyMcpProposalResponse { Id = proposalId, Link = proposal.Link });
    }

    public override Task DiscardMcpProposalAsync(Guid proposalId, CancellationToken cancellationToken = default)
    {
        if (DiscardException is not null)
        {
            return Task.FromException(DiscardException);
        }

        Discarded.Add(proposalId);
        Proposals.RemoveAll(p => p.Id == proposalId);
        return Task.CompletedTask;
    }
}
