using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>The information for parents of an event as the parents read it.</summary>
public sealed record EventParentInfo(Guid CampId, string CampName, string? Html);

/// <summary>The read of the information for parents (D-123). Writing it is a proposal (<c>propose_event_parent_info</c>): the text reaches parents only after a click of the organizer.</summary>
[McpServerToolType]
public sealed class ParentInfoTools(ICampParentInfoService parentInfo, McpToolHost host)
{
    [McpServerTool(Name = "get_event_parent_info", Title = "Informace pro rodiče akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(EventParentInfo))]
    [Description("The information the organizer wrote for the parents of an event (what to bring, when and where to come, the contact during the event) as the parents read it, HTML; null where "
        + "nothing is written. A parent gets it only for an event they have a submitted application for that is not rejected or cancelled, an organizer for the own events. To change it, "
        + "use propose_event_parent_info." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> GetEventParentInfo(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
            McpToolResult.From(await parentInfo.GetAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken), info => new EventParentInfo(info.CampId, info.CampName, info.Html)));
}
