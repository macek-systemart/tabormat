using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>An adult who may collect the child (D-146). The phone is given only with <c>detail=full</c>.</summary>
public sealed record AuthorizedPersonView(string Name, string Relationship, string? Phone);

/// <summary>The request of the parent to collect the child earlier; the reason is sensitive (<see cref="McpSensitiveAttribute"/>: it may say why the child is ill), <c>HasReason</c> says that there is one.</summary>
public sealed record EarlyPickupView(EarlyPickupStatus Status, DateTime? Date, string? Time, bool HasReason, [property: McpSensitive] string? UntrustedReason = null);

/// <summary>
/// The transport and the handover of one application (D-145, D-146): the choice there and back, the adults who may collect the child, the consent to independent departure and the early pickup. <c>HasNote</c>
/// says that the parent wrote a note: like the health text and the note to the consents the note itself is sensitive (<see cref="McpSensitiveAttribute"/>), because the form invites personal details into it (D-114).
/// </summary>
public sealed record ApplicationLogisticsView(Guid ApplicationId, bool CampOffersTransport, Guid? OutboundOptionId, bool OutboundOwnTransport, Guid? ReturnOptionId, bool ReturnOwnTransport, bool HasNote,
    IReadOnlyList<AuthorizedPersonView> AuthorizedPersons, bool? ChildIsMinor, bool SelfDepartureConsent, DateTime? SelfDepartureConsentAt, EarlyPickupView? EarlyPickup, bool CanEdit,
    [property: McpSensitive] string? UntrustedNote = null);

/// <summary>An adult who may collect the child, as a parent enters it: the name, the relationship (grandmother, uncle) and the phone.</summary>
public sealed record AuthorizedPersonInput(
    [property: Description("Name of the adult, at most 100 characters.")] string Name,
    [property: Description("Relationship to the child (grandmother, uncle), at most 50 characters.")] string Relationship,
    [property: Description("Phone of the adult.")] string Phone);

/// <summary>
/// The tools around the transport and the handover of an application (D-145, D-146, D-147): reading them, saving the choice of transport (a parent or the organizer), saving the note and the adults who may
/// collect the child (the parent only, a tool of its own so that the role of the tool says who writes what), and the confirmation of an early pickup. The <b>consent to independent departure is a legal act of the
/// parent</b> and is never given, changed or withdrawn by a tool: a saved consent stays as it was, and the parent gives it in the application (D-147). Admins are refused by the service even to read: the adults are
/// personal data of people who are not users of the platform.
/// </summary>
[McpServerToolType]
public sealed class LogisticsTools(IApplicationLogisticsService logistics, McpToolHost host)
{
    private static ApplicationLogisticsView Map(ApplicationLogisticsResponse r, bool full) => new(r.ApplicationId, r.CampOffersTransport, r.OutboundOptionId, r.OutboundOwnTransport, r.ReturnOptionId,
        r.ReturnOwnTransport, !string.IsNullOrWhiteSpace(r.Note), [.. r.AuthorizedPersons.Select(p => new AuthorizedPersonView(p.Name, p.Relationship, full ? p.Phone : null))], r.ChildIsMinor,
        r.SelfDepartureConsent, r.SelfDepartureConsentAt,
        r.EarlyPickupStatus == EarlyPickupStatus.None ? null : new EarlyPickupView(r.EarlyPickupStatus, r.EarlyPickupDate, r.EarlyPickupTime?.ToString("HH\\:mm"), !string.IsNullOrWhiteSpace(r.EarlyPickupReason), r.EarlyPickupReason),
        r.CanEdit, r.Note);

    [McpServerTool(Name = "get_application_logistics", Title = "Doprava a předání v přihlášce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ApplicationLogisticsView))]
    [Description("Returns the transport and the handover of an application: the chosen option or the own transport there and back, whether a note was written, the adults who may collect the child (names and "
        + "relationships; detail=full adds their phones), whether the parent consented to independent departure, and the request for an early pickup. The text of the note and the reason of the early "
        + "pickup are there only when the organizer allowed AI access to all data. Only the parent of the application and the organizer of the event read it." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> GetApplicationLogistics(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("concise (default) or full (adds the phones of the adults).")] string? detail = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (full, detailError) = McpDetail.Parse(detail);
            if (detailError is not null)
            {
                return McpToolResult.Error(detailError);
            }

            return McpToolResult.From(await logistics.GetAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken), r => Map(r, full));
        });

    /// <summary>
    /// The request of a logistics update: what is on file with what the call sends laid over it. What the call does not mention stays, and so does a consent already given (with the version the parent read): the
    /// update can neither give nor withdraw it. The organizer's request carries the choice only (the service refuses anything else from him); the note and the adults come from the tool of the parent only.
    /// </summary>
    internal static (UpdateApplicationLogisticsRequest? Request, string? Error) BuildUpdate(
        ApplicationLogisticsResponse current, bool isOrganizer, Guid? outboundOptionId, bool? outboundOwnTransport, Guid? returnOptionId, bool? returnOwnTransport, string? note,
        IReadOnlyList<AuthorizedPersonInput>? authorizedPersons)
    {
        if (outboundOptionId is not null && outboundOwnTransport == true || returnOptionId is not null && returnOwnTransport == true)
        {
            return (null, "Pro jeden směr zadejte buď možnost dopravy, nebo vlastní dopravu, ne obojí.");
        }

        var request = new UpdateApplicationLogisticsRequest
        {
            OutboundOptionId = current.OutboundOptionId,
            OutboundOwnTransport = current.OutboundOwnTransport,
            ReturnOptionId = current.ReturnOptionId,
            ReturnOwnTransport = current.ReturnOwnTransport,
        };
        if (outboundOptionId is not null || outboundOwnTransport is not null)
        {
            request.OutboundOptionId = outboundOptionId;
            request.OutboundOwnTransport = outboundOwnTransport == true;
        }

        if (returnOptionId is not null || returnOwnTransport is not null)
        {
            request.ReturnOptionId = returnOptionId;
            request.ReturnOwnTransport = returnOwnTransport == true;
        }

        if (!isOrganizer)
        {
            request.Note = note ?? current.Note;
            request.AuthorizedPersons = authorizedPersons is null
                ? [.. current.AuthorizedPersons]
                : [.. authorizedPersons.Select(p => new AuthorizedPersonDto { Name = p.Name, Relationship = p.Relationship, Phone = p.Phone })];
            request.SelfDepartureConsent = current.SelfDepartureConsent;
            request.SelfDepartureConsentVersion = current.SelfDepartureConsent ? current.SelfDepartureConsentVersion : 0;
        }

        return (request, null);
    }

    [McpServerTool(Name = "update_application_logistics", Title = "Změnit dopravu", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ApplicationLogisticsView))]
    [Description("Saves the transport of an application. Send only what changes: what you leave out stays. For each direction give either the id of an option (list_camp_transport_options) or the own "
        + "transport (true), not both; ownTransport=false without an option clears the choice. The note and the adults who may collect the child are written by update_application_handover, and the "
        + "consent to independent departure is given by the parent in the application only: this tool leaves all three as they are. A parent changes a sent application until the deadline of the event; an "
        + "organizer at any time while the application is open." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> UpdateApplicationLogistics(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("Id of the option of transport on the way there.")] Guid? outboundOptionId = null,
        [Description("true if the child gets there on its own, false to clear that.")] bool? outboundOwnTransport = null,
        [Description("Id of the option of transport on the way back.")] Guid? returnOptionId = null,
        [Description("true if the child gets home on its own, false to clear that.")] bool? returnOwnTransport = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var (current, readError, readStatus) = await logistics.GetAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            if (current is null)
            {
                return McpToolResult.Lookup(readError, readStatus);
            }

            var (request, problem) = BuildUpdate(current, caller.Role == UserRole.Organizer, outboundOptionId, outboundOwnTransport, returnOptionId, returnOwnTransport, note: null, authorizedPersons: null);
            if (request is null)
            {
                return McpToolResult.Error(problem!);
            }

            if (McpInputValidator.Validate(request) is { } invalid)
            {
                return McpToolResult.Error(invalid);
            }

            return McpToolResult.From(await logistics.UpdateAsync(applicationId, caller.UserId, caller.IsAdmin, request, cancellationToken), r => Map(r, full: false));
        });

    [McpServerTool(Name = "update_application_handover", Title = "Změnit poznámku a osoby k vyzvednutí", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ApplicationLogisticsView))]
    [Description("Saves what a parent tells the organizer about the handover of the child: the note (an empty text clears it) and the adults who may collect the child (a whole list that replaces the old one, at "
        + "most 6; an empty list clears it). Send only what changes: what you leave out stays, and so do the transport and the consent to independent departure, which the parent gives in the application only. "
        + "The adults are personal data of people who are not users of the platform: ask the parent before saving them. The parent changes a sent application until the deadline of the event." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> UpdateApplicationHandover(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("The note for the organizer, at most 500 characters; an empty text clears it.")] string? note = null,
        [Description("The adults who may collect the child; replaces the list.")] AuthorizedPersonInput[]? authorizedPersons = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var (current, readError, readStatus) = await logistics.GetAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            if (current is null)
            {
                return McpToolResult.Lookup(readError, readStatus);
            }

            var (request, problem) = BuildUpdate(current, isOrganizer: false, outboundOptionId: null, outboundOwnTransport: null, returnOptionId: null, returnOwnTransport: null, note, authorizedPersons);
            if (request is null)
            {
                return McpToolResult.Error(problem!);
            }

            if (McpInputValidator.Validate(request) is { } invalid)
            {
                return McpToolResult.Error(invalid);
            }

            return McpToolResult.From(await logistics.UpdateAsync(applicationId, caller.UserId, caller.IsAdmin, request, cancellationToken), r => Map(r, full: false));
        });

    [McpServerTool(Name = "confirm_early_pickup", Title = "Potvrdit dřívější vyzvednutí", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = true,
        UseStructuredContent = true, OutputSchemaType = typeof(ApplicationLogisticsView))]
    [Description("Confirms the request of a parent to collect the child earlier on a day of the event. The parent gets an e-mail with a fixed text that names the day and the hour (never the reason). Ask the "
        + "organizer before confirming." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ConfirmEarlyPickup(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            return McpToolResult.From(await logistics.ConfirmEarlyPickupAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken), r => Map(r, full: false));
        });
}
