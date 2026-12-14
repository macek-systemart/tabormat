using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>An offer of a place to a waiting application: until when the place is reserved for the parent (D-129).</summary>
public sealed record WaitlistOfferView(Guid OfferId, Guid ApplicationId, Guid CampId, WaitlistOfferStatus Status, DateTime OfferedAt, DateTime ExpiresAt);

/// <summary>One waiting application of an event. <c>SubmittedAt</c>, <c>ParentEmail</c> and <c>ParentPhone</c> come only with <c>detail=full</c>.</summary>
public sealed record WaitlistEntryView(Guid ApplicationId, int Position, string? ChildFirstName, string? ChildLastName, int? Age, DateTime? SubmittedAt, string? ParentEmail,
    string? ParentPhone, WaitlistOfferView? Offer);

/// <summary>The waitlist of an event: where the event stands and one page of the waiting applications in the order of the line.</summary>
public sealed record WaitlistView(Guid CampId, int Capacity, int OccupiedPlaces, int FreePlaces, bool AllowWaitlist, int OfferValidDays, McpPage<WaitlistEntryView> Waiting);

/// <summary>What happened to the application and to the offer after the parent answered it.</summary>
public sealed record WaitlistAnswerView(Guid ApplicationId, Guid CampId, ApplicationStatus Status, WaitlistOfferStatus OfferStatus);

/// <summary>
/// The tool with which an organizer reads the waitlist of a full event through an AI assistant (D-128, D-129): who waits, in which order, and whether a place was already offered to them.
/// Organizers only; the event is always the organizer's own (the service refuses another's like a missing one).
/// </summary>
[McpServerToolType]
public sealed class WaitlistTools(IWaitlistService waitlist, McpToolHost host)
{
    [McpServerTool(Name = "list_waitlist", Title = "Náhradníci akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(WaitlistView))]
    [Description("Lists the waiting applications (substitutes) of one event of the organizer in the order of the line (the earlier submission goes first), with the capacity of the event, "
        + "how many places are free and whether a place was already offered to each. The line is a suggestion: the organizer may offer a free place to anybody who waits (offer_waitlist_spot). "
        + "detail=full adds the e-mail and phone of the parent and the time of submission. Returns one page; pass nextCursor as cursor to get the next one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListWaitlist(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("concise (default) or full.")] string? detail = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, pagingError) = McpPaging.Resolve(cursor, limit);
            var (full, detailError) = McpDetail.Parse(detail);
            if ((pagingError ?? detailError) is { } problem)
            {
                return McpToolResult.Error(problem);
            }

            var answer = await waitlist.GetWaitlistAsync(campId, caller.UserId, caller.IsAdmin, page, pageSize, cancellationToken);
            return McpToolResult.From(answer, w => new WaitlistView(w.CampId, w.Capacity, w.OccupiedPlaces, w.FreePlaces, w.AllowWaitlist, w.WaitlistOfferDays,
                McpPaging.Of<WaitlistEntryView>(
                    [.. w.Items.Select(i => new WaitlistEntryView(i.ApplicationId, i.Position, i.ChildFirstName, i.ChildLastName, i.Age, full ? i.SubmittedAt : null,
                        full ? i.ParentEmail : null, full ? i.ParentPhone : null,
                        i.Offer is null ? null : new WaitlistOfferView(i.Offer.OfferId, i.Offer.ApplicationId, i.Offer.CampId, i.Offer.Status, i.Offer.OfferedAt, i.Offer.ExpiresAt)))],
                    w.TotalCount, w.Page, w.PageSize)));
        });
}

/// <summary>
/// The tools with which the waitlist of a full event is run through an AI assistant (D-128, D-129): the organizer offers a free place to a waiting application, and the parent accepts or
/// declines the offer. How long the place is reserved is a setting of the event (<c>Camp.WaitlistOfferDays</c>), never an argument, and the e-mail that tells the parent is the fixed
/// template of the event: an assistant writes no word of it (D-120, D-121). The application is always the caller's own (the organizer's event, the parent's application): the services
/// refuse another's like a missing one.
/// </summary>
[McpServerToolType]
public sealed class WaitlistWriteTools(IWaitlistService waitlist, McpWriteGuard guard, McpToolHost host)
{
    [McpServerTool(Name = "offer_waitlist_spot", Title = "Nabídnout místo náhradníkovi", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = true, UseStructuredContent = true,
        OutputSchemaType = typeof(WaitlistOfferView))]
    [Description("Offers a free place of the event to one waiting application (a substitute, see list_waitlist). The place is reserved for the parent for the number of days the event sets "
        + "(offerValidDays in list_waitlist) and the parent gets an e-mail with the offer in the template of the event; the parent accepts or declines it in the application. Fails when no place is "
        + "free or an offer to this application is still open. The line is a suggestion, not a rule: the organizer may offer the place to anybody who waits, and nobody is offered a place "
        + "by itself when one frees up. Ask the organizer which application gets the place.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> OfferWaitlistSpot(
        ClaimsPrincipal user,
        [Description("Id of the waiting application.")] Guid applicationId,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            if (guard.SpendEmails(caller.UserId, 1) is { } refusal)
            {
                return refusal;
            }

            var answer = await waitlist.OfferPlaceAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, o => new WaitlistOfferView(o.OfferId, o.ApplicationId, o.CampId, o.Status, o.OfferedAt, o.ExpiresAt));
        });

    [McpServerTool(Name = "accept_waitlist_offer", Title = "Přijmout nabídnuté místo", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(WaitlistAnswerView))]
    [Description("Accepts the place the organizer offered to a waiting application of the parent: the application takes the place and goes on as any other new application (the organizer "
        + "decides about it as usual). Only before the offer lapses. Ask the parent first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> AcceptWaitlistOffer(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var answer = await waitlist.AcceptOfferAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, r => new WaitlistAnswerView(r.ApplicationId, r.CampId, r.Status, r.OfferStatus));
        });

    [McpServerTool(Name = "decline_waitlist_offer", Title = "Odmítnout nabídnuté místo", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = true, UseStructuredContent = true,
        OutputSchemaType = typeof(WaitlistAnswerView))]
    [Description("Declines the place the organizer offered to a waiting application of the parent. The offer is closed and the place goes back to the organizer, who is told by e-mail; the application "
        + "stays on the waitlist in its place of the line, and the organizer may offer a place again. This cannot be taken back by the parent: ask the parent first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> DeclineWaitlistOffer(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var answer = await waitlist.DeclineOfferAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, r => new WaitlistAnswerView(r.ApplicationId, r.CampId, r.Status, r.OfferStatus));
        });
}
