using System.Text.Json.Nodes;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

/// <summary>
/// A draft of an e-mail to the parents of several applications of an event that an assistant wrote (D-123, D-126): the subject, the text with the variables of <see cref="Tabormat.Shared.ReplyVariables"/>
/// and the applications whose parents it is for. The text reaches a parent only when a person sends it from the form of the bulk e-mail ("Upravit a odeslat", the same REST path, with the signature,
/// the template of the event and the attachments), so this kind never sends anything: the click "Použít" of the generic list is refused here, and the proposal is closed by the send of the person
/// (<see cref="McpProposalService.ClaimBulkEmailDraftAsync"/>) or by throwing it away.
/// </summary>
public sealed class BulkEmailProposalKind(McpProposalOwnership ownership, IBulkEmailService bulk) : McpProposalKind<BulkEmailRequest>
{
    public const string Code = "bulk_email";

    public const string NotSentHereText = "Koncept hromadného e-mailu se neodesílá tlačítkem Použít. Otevřete ho tlačítkem Upravit a odeslat, přečtěte si text a odešlete ho sami.";

    public override string Kind => Code;

    public override string Title => "Koncept hromadného e-mailu";

    public override string? TargetType => "Camp";

    public override bool Creates => true;

    public override string? ApplyRefusal => NotSentHereText;

    public override IReadOnlyList<McpProposalField> Fields { get; } =
    [
        new("applicationIds", "Příjemci (přihlášky)", IsCount: true),
        new("subject", "Předmět", HasVariables: true),
        new("body", "Text e-mailu", HasVariables: true),
    ];

    protected override async Task<(BulkEmailRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        return camp is null ? (null, null, error, status) : (new BulkEmailRequest(), camp.Name, null, 200);
    }

    protected override Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(Guid? targetId, BulkEmailRequest request, Caller caller, CancellationToken cancellationToken) =>
        Task.FromResult<(Guid?, string?, int)>((null, NotSentHereText, StatusCodes.Status409Conflict));

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=participants" : null;

    public override async Task<int?> RecipientCountAsync(Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        if (targetId is not { } campId || delta["applicationIds"] is not JsonArray items)
        {
            return null;
        }

        var ids = items.Select(i => Guid.TryParse(i?.GetValue<string>(), out var id) ? id : (Guid?)null).OfType<Guid>().ToList();
        var (recipients, _, _) = await bulk.ListRecipientsAsync(campId, caller.UserId, caller.IsAdmin, ids, cancellationToken);
        return recipients?.ParentCount;
    }
}
