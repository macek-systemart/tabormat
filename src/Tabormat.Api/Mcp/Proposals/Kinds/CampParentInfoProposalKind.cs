using System.Text.Json.Nodes;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

/// <summary>The information for parents of an event (D-123): the HTML the organizer would write in the card "Informace pro rodiče", set by the same service as the REST call (cleaned, 50 000 characters at most).</summary>
public sealed class CampParentInfoProposalKind(ICampParentInfoService parentInfo) : McpProposalKind<UpdateCampParentInfoRequest>
{
    public const string Code = "camp_parent_info";

    public override string Kind => Code;

    public override string Title => "Informace pro rodiče";

    public override string? TargetType => "Camp";

    public override IReadOnlyList<McpProposalField> Fields { get; } = [new("html", "Informace pro rodiče", IsHtml: true)];

    protected override async Task<(UpdateCampParentInfoRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        if (targetId is not { } campId)
        {
            return (null, null, "Chybí akce.", 400);
        }

        // Only an organizer makes a proposal (the policy of the tool), and the write at the click is refused by the service to anybody but the owner of the event.
        var (info, error, status) = await parentInfo.GetAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken);
        return info is null ? (null, null, error, status) : (new UpdateCampParentInfoRequest { Html = info.Html }, info.CampName, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, UpdateCampParentInfoRequest request, Caller caller, CancellationToken cancellationToken)
    {
        var (response, error, status) = await parentInfo.UpdateAsync(targetId!.Value, caller.UserId, caller.IsAdmin, request, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=parent-info" : null;
}
