using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>What the parent of an application may change now (D-143): the mode, the last day, why it is closed, and the custom questions marked "may be changed after sending".</summary>
public sealed record ApplicationEditStateView(Guid ApplicationId, ApplicationEditMode Mode, DateTime Deadline, string? ClosedReason, IReadOnlyList<Guid> EditableCustomFieldIds, bool? ChildIsMinor);

/// <summary>One change of a sent application (D-144). A field the history keeps no value of (the birth number, the insurer, a health field, a sensitive answer) has <c>ValuesHidden</c> and no values.</summary>
public sealed record ChangeLogItemView(Guid Id, DateTime ChangedAt, ChangeActor Actor, string FieldLabel, string? UntrustedOldValue, string? UntrustedNewValue, bool ValuesHidden);

/// <summary>
/// One field of a request for a correction. The birth number and the insurer are <b>masked</b> (<c>Masked</c>, no values) without the access to every value (<see cref="McpDataAccess"/>;
/// D-108, D-147); a value the service itself keeps back (a decided request) is masked always.
/// </summary>
public sealed record ChangeRequestFieldView(string Key, string Label, string? UntrustedCurrentValue, string? UntrustedRequestedValue, bool Masked);

/// <summary>A request of a parent to correct the core of the child after sending (D-144). What the parent wrote to it and what the organizer answered are sensitive (<see cref="McpSensitiveAttribute"/>).</summary>
public sealed record ChangeRequestView(Guid Id, Guid ApplicationId, Guid CampId, string CampName, string? ChildName, ChangeRequestStatus Status, DateTime CreatedAt,
    DateTime? DecidedAt, IReadOnlyList<ChangeRequestFieldView> Fields, bool HasMaskedFields, [property: McpSensitive] string? UntrustedNote = null,
    [property: McpSensitive] string? DecisionNote = null);

/// <summary>The decision of an organizer about a request for a correction.</summary>
public enum ChangeRequestDecision
{
    Approve,
    Reject,
}

/// <summary>
/// The tools around what a parent changes in a sent application (D-143, D-144, D-147): what may be changed now, the history of the changes, and the requests to correct the core of the child (name, date of
/// birth): the parent asks, the organizer approves or rejects. The birth number and the insurer can be asked for only in the application and are masked in what an assistant reads unless the owner gave it
/// access to every value; a request with a masked field is approved in the application, because an assistant would approve what it cannot see.
/// </summary>
[McpServerToolType]
public sealed class ChangeRequestTools(IApplicationEditService edit, IApplicationChangeLogService changeLog, IApplicationChangeRequestService requests, McpToolHost host)
{
    private static bool IsMasked(ChangeRequestFieldResponse field) =>
        field.ValuesHidden || !McpDataAccess.AllowsSensitive && field.Key is ApplicationChangeRequestService.KeyBirthNumber or ApplicationChangeRequestService.KeyHealthInsurance;

    internal static ChangeRequestView Map(ChangeRequestResponse r)
    {
        var fields = r.Fields.Select(f => IsMasked(f)
            ? new ChangeRequestFieldView(f.Key, f.Label, null, null, true)
            : new ChangeRequestFieldView(f.Key, f.Label, f.CurrentValue, f.RequestedValue, false)).ToList();
        return new ChangeRequestView(r.Id, r.ApplicationId, r.CampId, r.CampName, r.ChildName, r.Status, r.CreatedAt, r.DecidedAt, fields, fields.Any(f => f.Masked),
            r.Note, r.DecisionNote);
    }

    [McpServerTool(Name = "get_application_edit_state", Title = "Co jde v přihlášce změnit", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ApplicationEditStateView))]
    [Description("Returns what the parent of an application may change now: Full (a draft or an application returned for completion), AfterSubmit (a sent one, until the deadline of the event: guardian "
        + "contacts, the answers to the questions marked as changeable, the transport) or Closed (with the reason). The name, the date of birth, the birth number and the insurer of the child are changed "
        + "after sending only through a request for a correction.")]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> GetApplicationEditState(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller => McpToolResult.From(await edit.GetEditStateAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken),
            s => new ApplicationEditStateView(s.ApplicationId, s.Mode, s.Deadline, s.ClosedReason, [.. s.EditableCustomFieldIds], s.ChildIsMinor)));

    [McpServerTool(Name = "get_application_change_log", Title = "Historie změn přihlášky", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<ChangeLogItemView>))]
    [Description("Lists the changes of a sent application, newest first: when, who (the parent, the organizer or an approved correction), which field and what it was before and after. The history "
        + "never keeps the values of the birth number, the insurer, the health text and a sensitive answer, so such a field shows only that it changed, whatever the assistant may read. Addresses and the "
        + "answers to questions that became sensitive later are shown only when the organizer allowed AI access to all data. Only the parent of the application and the organizer of the event read it."
        + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> GetApplicationChangeLog(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            if (error is not null)
            {
                return McpToolResult.Error(error);
            }

            var answer = await changeLog.ListAsync(applicationId, caller.UserId, caller.IsAdmin, hideSensitive: !McpDataAccess.AllowsSensitive, cancellationToken: cancellationToken);
            return McpToolResult.From(answer, list => McpPaging.Slice<ChangeLogItemView>(
                [.. list.Select(i => new ChangeLogItemView(i.Id, i.ChangedAt, i.Actor, i.FieldLabel, i.OldValue, i.NewValue, i.ValuesHidden))], page, pageSize));
        });

    [McpServerTool(Name = "list_change_requests", Title = "Žádosti o opravu údajů přihlášky", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<ChangeRequestView>))]
    [Description("Lists the requests to correct the name or the date of birth of the child of one application after sending, newest first, optionally of one status. Only the parent of the application and "
        + "the organizer of the event read them. The birth number and the insurer are masked unless the organizer allowed AI access to all data; the birth number is then shown only to the organizer and "
        + "only while the request is Pending (a decided request does not keep it), as in the application." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> ListChangeRequests(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("Pending, Approved, Rejected or Withdrawn.")] ChangeRequestStatus? status = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            if (error is not null)
            {
                return McpToolResult.Error(error);
            }

            var ofApplication = await requests.ListByApplicationAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(ofApplication, list => McpPaging.Slice<ChangeRequestView>([.. list.Where(r => status is null || r.Status == status).Select(Map)], page, pageSize));
        });

    [McpServerTool(Name = "list_camp_change_requests", Title = "Žádosti o opravu údajů akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<ChangeRequestView>))]
    [Description("Lists the requests of parents to correct the name or the date of birth of a child after sending. With campId all requests of that event (optionally of one status); without it the requests "
        + "that wait for a decision in all the events of the organizer. The insurer is masked unless the organizer allowed AI access to all data, and the birth number is masked always: "
        + "list_change_requests of the application shows it with that access." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListCampChangeRequests(
        ClaimsPrincipal user,
        [Description("Id of the event; leave it out for the requests that wait for a decision in all your events.")] Guid? campId = null,
        [Description("With campId: Pending, Approved, Rejected or Withdrawn.")] ChangeRequestStatus? status = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            if (error is not null)
            {
                return McpToolResult.Error(error);
            }

            if (campId is { } camp)
            {
                var ofCamp = await requests.ListByCampAsync(camp, caller.UserId, caller.IsAdmin, status, page, pageSize, cancellationToken);
                return McpToolResult.From(ofCamp, p => McpPaging.Of(p, Map));
            }

            if (status is not null)
            {
                return McpToolResult.Error("Stav se zadává spolu s campId.");
            }

            return await host.RunAsOrganizerAsync(user, async (organizerCaller, organizerId) =>
            {
                var waiting = await requests.ListPendingByOrganizerAsync(organizerId, organizerCaller.UserId, organizerCaller.IsAdmin, null, page, pageSize, cancellationToken);
                return McpToolResult.From(waiting, p => McpPaging.Of(p, Map));
            }, cancellationToken);
        });

    [McpServerTool(Name = "request_application_correction", Title = "Požádat o opravu údajů dítěte", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ChangeRequestView))]
    [Description("Asks the organizer to correct the first name, the last name or the date of birth (yyyy-MM-dd) of the child of a sent application, with a short note why. The organizer approves or rejects it "
        + "in the application; until then nothing changes. The birth number and the insurer cannot be asked for through this tool: the parent does that in the application. For a Czech child whose date of "
        + "birth follows from the birth number the request has to be made in the application." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> RequestApplicationCorrection(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("The corrected first name, 2 to 50 characters.")] string? firstName = null,
        [Description("The corrected last name, 2 to 50 characters.")] string? lastName = null,
        [Description("The corrected date of birth, yyyy-MM-dd.")] string? dateOfBirth = null,
        [Description("A short note for the organizer (why), at most 500 characters.")] string? note = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var (date, dateError) = McpToolHost.ParseDate(dateOfBirth, "dateOfBirth");
            if (dateError is not null)
            {
                return McpToolResult.Error(dateError);
            }

            var request = new CreateChangeRequestRequest { FirstName = firstName, LastName = lastName, DateOfBirth = date, Note = note };
            if (McpInputValidator.Validate(request) is { } invalid)
            {
                return McpToolResult.Error(invalid);
            }

            return McpToolResult.From(await requests.CreateAsync(applicationId, caller.UserId, caller.IsAdmin, request, cancellationToken), Map);
        });

    [McpServerTool(Name = "review_change_request", Title = "Rozhodnout o žádosti o opravu", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = true,
        UseStructuredContent = true, OutputSchemaType = typeof(ChangeRequestView))]
    [Description("Approves or rejects a request of a parent to correct the data of a child. Approving writes the requested values into the application and the parent gets an e-mail with a fixed text that "
        + "names the fields; rejecting leaves the application as it is, and the parent gets a fixed text without a reason (a reason is written in the application). A request with a masked "
        + "field (masked=true: the birth number or the insurer) cannot be approved here: approve it in the application. This cannot be taken back: ask the organizer first." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ReviewChangeRequest(
        ClaimsPrincipal user,
        [Description("Id of the application the request belongs to.")] Guid applicationId,
        [Description("Id of the request (list_change_requests).")] Guid requestId,
        [Description("Approve or Reject.")] ChangeRequestDecision decision,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("ChangeRequest", requestId);
            var (list, listError, listStatus) = await requests.ListByApplicationAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            if (list is null)
            {
                return McpToolResult.Lookup(listError, listStatus);
            }

            var request = list.FirstOrDefault(r => r.Id == requestId);
            if (request is null)
            {
                return McpToolResult.Lookup("Žádost nenalezena.", 404);
            }

            if (decision == ChangeRequestDecision.Approve && Map(request).HasMaskedFields)
            {
                return McpToolResult.Error("Žádost mění rodné číslo nebo pojišťovnu, které asistent nevidí, takže ji neschvaluje. Schvalte ji v aplikaci.");
            }

            var answer = decision == ChangeRequestDecision.Approve
                ? await requests.ApproveAsync(requestId, caller.UserId, caller.IsAdmin, cancellationToken)
                : await requests.RejectAsync(requestId, caller.UserId, caller.IsAdmin, new RejectChangeRequestRequest(), cancellationToken);
            return McpToolResult.From(answer, Map);
        });
}
