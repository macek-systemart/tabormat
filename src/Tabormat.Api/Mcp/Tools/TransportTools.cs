using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>One option of transport of an event (D-145): the way there or back, where and when. <c>Chosen</c> (how many applications chose it) is given to the organizer only.</summary>
public sealed record TransportOptionView(Guid Id, TransportDirection Direction, string Name, string? Place, string Time, int? Chosen);

/// <summary>The options of transport of an event.</summary>
public sealed record TransportOptionsView(Guid CampId, IReadOnlyList<TransportOptionView> Options);

/// <summary>A child in the overview "Kdo jak přijede": the name and the age, never a phone, a note, the adults who may collect the child, a birth number or health data (D-145, D-146).</summary>
public sealed record TransportChildView(Guid ApplicationId, string? FirstName, string? LastName, int? Age);

/// <summary>One group of the overview: an option, the own transport, or the children who chose nothing.</summary>
public sealed record TransportGroupView(TransportDirection Direction, TransportOverviewGroupKind Kind, Guid? OptionId, string Name, string? Place, string? Time, IReadOnlyList<TransportChildView> Children);

/// <summary>Who comes how: the children of an event grouped by the way there and the way back.</summary>
public sealed record TransportOverviewView(Guid CampId, string CampName, int ApplicationCount, IReadOnlyList<TransportGroupView> Groups);

/// <summary>
/// The tools around the transport of an event (D-145, D-147): the options (read by the organizer and by a parent who may read the event), the overview "Kdo jak přijede" for the organizer, and the removal of
/// an option nobody chose. The name and the place of an option are texts that parents read, so an assistant never writes them: it proposes them (<c>propose_transport_option</c>) and the organizer clicks "Použít".
/// </summary>
[McpServerToolType]
public sealed class TransportTools(ICampTransportService options, ITransportOverviewService overview, McpToolHost host)
{
    private static TransportOptionView Map(TransportOptionResponse o) => new(o.Id, o.Direction, o.Name, o.Place, o.Time.ToString("HH\\:mm"), o.Chosen);

    [McpServerTool(Name = "list_camp_transport_options", Title = "Možnosti dopravy akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(TransportOptionsView))]
    [Description("Lists the options of transport of an event: the way there (on the first day) and the way back (on the last day), each with a name, a place and an hour. The organizer also sees how many applications "
        + "chose each option." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> ListCampTransportOptions(ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller => McpToolResult.From(await options.GetByCampIdAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken),
            list => new TransportOptionsView(campId, [.. list.Select(Map)])));

    [McpServerTool(Name = "get_transport_overview", Title = "Kdo jak přijede", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(TransportOverviewView))]
    [Description("Returns who comes how to an event of the organizer: for the way there and the way back the children of each option, those on their own transport and those who chose nothing yet, with the name "
        + "and the age of the child. No phone, note, birth number or health data is part of it." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> GetTransportOverview(ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller => McpToolResult.From(await overview.GetAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken),
            o => new TransportOverviewView(o.CampId, o.CampName, o.ApplicationCount, [.. o.Groups.Select(g => new TransportGroupView(g.Direction, g.Kind, g.OptionId, g.Name, g.Place,
                g.Time?.ToString("HH\\:mm"), [.. g.Children.Select(c => new TransportChildView(c.ApplicationId, c.FirstName, c.LastName, c.Age))]))])));

    [McpServerTool(Name = "delete_camp_transport_option", Title = "Smazat možnost dopravy", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ActionDone))]
    [Description("Deletes an option of transport of an event that no application chose (an option somebody chose is refused: the choice of a parent is not taken away silently). This cannot be taken back: "
        + "ask the organizer first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> DeleteCampTransportOption(
        ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, [Description("Id of the option.")] Guid optionId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("TransportOption", optionId);
            var (error, statusCode) = await options.DeleteAsync(campId, optionId, caller.UserId, caller.IsAdmin, cancellationToken);
            return error is null ? McpToolResult.Ok(new ActionDone("The option of transport was deleted.", optionId)) : McpToolResult.Lookup(error, statusCode);
        });
}
