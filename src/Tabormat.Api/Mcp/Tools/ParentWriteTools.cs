using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>An application as it is after a step of the parent: the id and where it stands.</summary>
public sealed record ApplicationDraftView(Guid ApplicationId, Guid CampId, ApplicationStatus Status);

/// <summary>One answer to a custom question: the id of the question and the value (text, number, true or false, a date as yyyy-MM-dd, a list of option values for a multiple choice).</summary>
public sealed record CustomFieldAnswer(
    [property: Description("Id of the question (list_camp_custom_fields).")] Guid CustomFieldId,
    [property: Description("The answer: a string, a number, true or false, or an array of strings for a multiple choice; null clears the answer.")] JsonElement? Value);

/// <summary>
/// A document of an application after the parent used a document of an earlier application again (W1, D-140): the copy waits for the review of the organizer. <c>UntrustedFileName</c> is the name
/// the parent gave the file at the first upload; <c>IssuedOn</c> and <c>Validity</c> are those of the copy (the server counts them, an assistant sets none).
/// </summary>
public sealed record DocumentReused(Guid DocumentId, Guid ApplicationId, Guid RequiredDocumentId, string UntrustedFileName, ApplicationDocumentStatus Status, DateTime? IssuedOn,
    DocumentValidityState Validity, string Note);

/// <summary>What one gap in an application is and what is to be done about it.</summary>
public sealed record SubmissionGapView(string Code, string Summary, IReadOnlyList<string> Items);

/// <summary>
/// The result of <c>submit_application</c>: either the application was sent (<c>Submitted</c>, the status and the time), or it was not and <c>Missing</c> says what the parent still has to
/// do, with <c>ContinueUrl</c> where to do it in Tabormat. Nothing is sent while anything is missing.
/// </summary>
public sealed record SubmitApplicationResult(bool Submitted, Guid ApplicationId, ApplicationStatus? Status, DateTime? SubmittedAt, IReadOnlyList<SubmissionGapView> Missing, [property: McpVerbatim] string? ContinueUrl, string Note);

/// <summary>
/// The tools with which a parent prepares and sends an application through an AI assistant (D-108, D-120): a draft for an event, the name and the date of birth of the child, the
/// guardians, the answers to the custom questions, the submission, and the cancellation and deletion of an application. What an assistant must not write is left to the parent in the
/// application: the consents, the birth number, the health insurance company and the health text of the child, the answers to questions the organizer marked sensitive, and the
/// uploads of documents; the only thing an assistant does with a document is to choose one the parent already uploaded for an earlier application of the same child
/// (<c>reuse_document</c>, W1), and it waits for the review of the organizer like an upload. Parents only; the application is always the parent's own (the service refuses another's like a missing one).
/// </summary>
[McpServerToolType]
public sealed class ParentWriteTools(
    IApplicationLifecycleService lifecycle, IApplicationDraftService drafts, IChildInfoService children, IGuardianService guardians, ICustomFieldValueService customFields,
    IApplicationSubmissionChecklist checklist, IApplicationDocumentService documents, IApplicationFileService files, IAuthService authService, IOptions<FrontendSettings> frontend,
    McpToolHost host)
{
    /// <summary>
    /// The address in the application where the parent continues with this very application: the wizard of the event opened on the draft (<c>?draft=</c>), or on the completion
    /// the organizer asked for (<c>?completion=</c>); without it the wizard would open the newest draft, which may be another one.
    /// </summary>
    private string ContinueUrl(Guid campId, Guid applicationId, bool isResubmission) =>
        $"{frontend.Value.BaseUrl.TrimEnd('/')}/parent/camps/{campId}/apply?{(isResubmission ? "completion" : "draft")}={applicationId}";

    private string ApplicationUrl(Guid applicationId) => $"{frontend.Value.BaseUrl.TrimEnd('/')}/parent/applications/{applicationId}";

    [McpServerTool(Name = "create_application_draft", Title = "Založit přihlášku", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ApplicationDraftView))]
    [Description("Starts an application (a draft, not sent) of a child to an event of the parent's choice. The registration of the event has to be open. Fill it in with "
        + "update_application_child, update_application_guardians and update_application_custom_fields; the consents, the birth number and the health data of the child the parent gives in "
        + "the application; then call submit_application.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> CreateApplicationDraft(ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Camp", campId);
            var (response, error, statusCode) = await lifecycle.CreateApplicationAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken);
            if (response is null)
            {
                return McpToolResult.Lookup(error, statusCode);
            }

            McpAudit.Target("Application", response.ApplicationId);
            return McpToolResult.Ok(new ApplicationDraftView(response.ApplicationId, response.CampId, response.Status));
        });

    [McpServerTool(Name = "update_application_child", Title = "Údaje o dítěti", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ChildProfile))]
    [Description("Writes the name, the date of birth, the gender and the nationality of the child of an application that is not sent yet (or was returned for completion). Send only what "
        + "changes. The birth number, the health insurance company and the health restrictions are never written, read or deleted by this tool: the parent fills them in in the "
        + "application. The first save of a child needs the first name, the last name and, where the event requires it, the date of birth (yyyy-MM-dd). Which fields the event asks for is in "
        + "applicationFields of get_camp; a field it hides is ignored." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> UpdateApplicationChild(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("First name, 2 to 50 characters.")] string? firstName = null,
        [Description("Last name, 2 to 50 characters.")] string? lastName = null,
        [Description("Date of birth, yyyy-MM-dd.")] string? dateOfBirth = null,
        [Description("Female, Male or Other.")] Gender? gender = null,
        [Description("Nationality as a two-letter country code (CZ, SK, DE).")] string? nationality = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var (date, dateError) = McpToolHost.ParseDate(dateOfBirth, "dateOfBirth");
            if (dateError is not null)
            {
                return McpToolResult.Error(dateError);
            }

            var answer = await children.UpdateChildBasicsAsync(applicationId, caller.UserId, new ChildBasicsUpdate(firstName, lastName, date, gender, nationality), caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, c => ApplicationTools.Map(applicationId, c));
        });

    /// <summary>
    /// The request of a guardians update: the guardians on file with what the call sends laid over them. The e-mail of the primary guardian is always the one of the account (the service
    /// requires it) and the postal addresses on file are kept (the tool neither shows nor writes them). <c>removeSecondary</c> drops the second guardian. What the event requires of a guardian
    /// the service decides, as for the form.
    /// </summary>
    internal static (UpsertGuardiansRequest? Request, string? Error) BuildGuardians(
        GetGuardiansResponse current, string accountEmail, string? firstName, string? lastName, Relationship? relationship, string? phone, string? secondFirstName, string? secondLastName,
        Relationship? secondRelationship, string? secondEmail, string? secondPhone, bool removeSecondary)
    {
        var primary = new PrimaryGuardianRequest
        {
            FirstName = firstName ?? current.PrimaryGuardian?.FirstName ?? string.Empty,
            LastName = lastName ?? current.PrimaryGuardian?.LastName ?? string.Empty,
            Relationship = relationship ?? current.PrimaryGuardian?.Relationship,
            Email = accountEmail,
            Phone = phone ?? current.PrimaryGuardian?.Phone ?? string.Empty,
            Address = current.PrimaryGuardian?.Address,
        };

        SecondaryGuardianRequest? secondary = null;
        var secondSent = secondFirstName is not null || secondLastName is not null || secondRelationship is not null || secondEmail is not null || secondPhone is not null;
        if (removeSecondary && secondSent)
        {
            return (null, "removeSecondary nelze zadat spolu s údaji druhého zákonného zástupce.");
        }

        if (!removeSecondary && (secondSent || current.SecondaryGuardian is not null))
        {
            var existing = current.SecondaryGuardian;
            secondary = new SecondaryGuardianRequest
            {
                FirstName = secondFirstName ?? existing?.FirstName,
                LastName = secondLastName ?? existing?.LastName,
                Relationship = secondRelationship ?? existing?.Relationship,
                Email = secondEmail ?? existing?.Email,
                Phone = secondPhone ?? existing?.Phone,
                Address = existing?.Address,
            };
        }

        return (new UpsertGuardiansRequest { PrimaryGuardian = primary, SecondaryGuardian = secondary }, null);
    }

    [McpServerTool(Name = "update_application_guardians", Title = "Zákonní zástupci", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(GuardiansOverview))]
    [Description("Writes the guardians of an application that is not sent yet (or was returned for completion). Send only what changes: what you leave out stays. The e-mail of the "
        + "first guardian is always the parent's own sign-in e-mail and the postal addresses are kept as they are. Ask the parent for the first name, the last name, the relationship "
        + "(Mother, Father, Guardian, Other) and the phone; which of them the event requires, and whether it asks for guardians at all, is in applicationFields of get_camp (a field it hides is "
        + "ignored). removeSecondary=true drops the second guardian." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> UpdateApplicationGuardians(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("First name of the first guardian, 2 to 50 characters.")] string? firstName = null,
        [Description("Last name of the first guardian, 2 to 50 characters.")] string? lastName = null,
        [Description("Relationship of the first guardian to the child.")] Relationship? relationship = null,
        [Description("Phone of the first guardian.")] string? phone = null,
        [Description("First name of the second guardian.")] string? secondFirstName = null,
        [Description("Last name of the second guardian.")] string? secondLastName = null,
        [Description("Relationship of the second guardian to the child.")] Relationship? secondRelationship = null,
        [Description("E-mail of the second guardian.")] [McpVerbatim] string? secondEmail = null,
        [Description("Phone of the second guardian.")] string? secondPhone = null,
        [Description("true to remove the second guardian.")] bool removeSecondary = false,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var (current, readError, readStatus) = await guardians.GetGuardiansAsync(applicationId, caller.UserId, caller.RoleName, caller.IsAdmin, cancellationToken);
            if (current is null)
            {
                return McpToolResult.Lookup(readError, readStatus);
            }

            var (account, accountError, accountStatus) = await authService.GetCurrentUserAsync(caller.UserId, cancellationToken);
            if (account is null)
            {
                return McpToolResult.Failure(accountError, accountStatus);
            }

            var (request, problem) = BuildGuardians(current, account.Email, firstName, lastName, relationship, phone, secondFirstName, secondLastName, secondRelationship, secondEmail,
                secondPhone, removeSecondary);
            if (request is null)
            {
                return McpToolResult.Error(problem!);
            }

            if (McpInputValidator.Validate(request) is { } invalid)
            {
                return McpToolResult.Error(invalid);
            }

            var answer = await guardians.UpsertGuardiansAsync(applicationId, caller.UserId, account.Email, request, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, r => new GuardiansOverview(applicationId, ApplicationTools.Map(r.PrimaryGuardian), ApplicationTools.Map(r.SecondaryGuardian)));
        });

    [McpServerTool(Name = "update_application_custom_fields", Title = "Odpovědi na vlastní pole", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ApplicationCustomFields))]
    [Description("Writes the answers to the custom questions of an application that is not sent yet (or was returned for completion). Only the questions you send are changed. A question the "
        + "organizer marked sensitive is refused (the parent answers it in the application), and so is a file question (the parent uploads the file in the application)." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> UpdateApplicationCustomFields(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("The answers: the id of the question and the value.")] CustomFieldAnswer[] values,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            if (values is null or { Length: 0 })
            {
                return McpToolResult.Error("Zadejte aspoň jednu odpověď.");
            }

            var (current, readError, readStatus) = await customFields.GetValuesAsync(applicationId, caller.UserId, caller.RoleName, caller.IsAdmin, cancellationToken);
            if (current is null)
            {
                return McpToolResult.Lookup(readError, readStatus);
            }

            var known = current.Values.ToDictionary(v => v.CustomFieldId);
            foreach (var answer in values)
            {
                if (!known.TryGetValue(answer.CustomFieldId, out var field))
                {
                    return McpToolResult.Error("Otázka s tímto id k přihlášce nepatří.");
                }

                if (field.IsSensitive)
                {
                    return McpToolResult.Error($"Otázka „{field.CustomFieldLabel}“ je označena jako citlivá, odpovědi na ni asistent nezapisuje. Rodič ji vyplní v aplikaci.");
                }

                if (field.FieldType == CustomFieldType.File)
                {
                    return McpToolResult.Error($"Na otázku „{field.CustomFieldLabel}“ se odpovídá souborem, který asistent nenahrává. Rodič ho nahraje v aplikaci.");
                }
            }

            var request = new UpdateCustomFieldValuesRequest
            {
                Values = [.. values.Select(a => new CustomFieldValueItemRequest { CustomFieldId = a.CustomFieldId, Value = a.Value is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } v ? v : null })],
            };
            var (response, error, statusCode) = await customFields.UpdateValuesAsync(applicationId, caller.UserId, request, caller.IsAdmin, cancellationToken);
            if (response is null)
            {
                return McpToolResult.Lookup(error, statusCode);
            }

            McpAudit.Affected(response.Values.Count);
            var (after, afterError, afterStatus) = await customFields.GetValuesAsync(applicationId, caller.UserId, caller.RoleName, caller.IsAdmin, cancellationToken);
            return after is null
                ? McpToolResult.Lookup(afterError, afterStatus)
                : McpToolResult.Ok(new ApplicationCustomFields(applicationId, [.. after.Values.Select(ApplicationTools.Map)], McpUntrusted.Notice));
        });

    [McpServerTool(Name = "submit_application", Title = "Odeslat přihlášku", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = true, UseStructuredContent = true,
        OutputSchemaType = typeof(SubmitApplicationResult))]
    [Description("Sends an application to the organizer (a confirmation e-mail goes to the parent). It checks first what is missing: the fields the event requires of the child and "
        + "the guardians, the consents, the required questions and documents. When anything is missing nothing is sent and the answer lists it with a link to the application, "
        + "where the parent finishes what an assistant cannot do (consents, birth number, health data, documents). Ask the parent before sending." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> SubmitApplication(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var (list, listError, listStatus) = await checklist.GetAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            if (list is null)
            {
                return McpToolResult.Lookup(listError, listStatus);
            }

            if (list.Gaps.Count > 0)
            {
                McpAudit.Affected(0);
                return McpToolResult.Ok(new SubmitApplicationResult(false, applicationId, null, null, [.. list.Gaps.Select(g => new SubmissionGapView(g.Code, g.Summary, g.Items))],
                    ContinueUrl(list.CampId, applicationId, list.IsResubmission), "Nothing was sent. The parent finishes the missing parts in Tabormat at continueUrl, then the application can be sent there or with this tool."));
            }

            var (response, error, statusCode) = await lifecycle.SubmitApplicationAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            return response is null
                ? McpToolResult.Lookup(error, statusCode)
                : McpToolResult.Ok(new SubmitApplicationResult(true, response.ApplicationId, response.Status, response.SubmittedAt, [], ApplicationUrl(response.ApplicationId),
                    response.Status == ApplicationStatus.Waitlisted
                        ? "The application was sent, but there was no place for it (the event is full, or its free places are for the substitutes who wait): it waits on the waitlist (status Waitlisted) and holds no place until the organizer offers one; the parent got a confirmation e-mail with the place in the line."
                        : "The application was sent; the parent got a confirmation e-mail."));
        });

    [McpServerTool(Name = "cancel_application", Title = "Zrušit přihlášku", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = true, UseStructuredContent = true,
        OutputSchemaType = typeof(ApplicationDraftView))]
    [Description("Cancels an application that was sent. The place is given up and the organizer is told. This cannot be taken back: ask the parent first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> CancelApplication(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var answer = await lifecycle.CancelApplicationAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, r => new ApplicationDraftView(r.ApplicationId, r.CampId, r.Status));
        });

    [McpServerTool(Name = "delete_application_draft", Title = "Smazat rozpracovanou přihlášku", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ActionDone))]
    [Description("Deletes an application that was never sent, with everything filled in. This cannot be taken back: ask the parent first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> DeleteApplicationDraft(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var (error, statusCode) = await drafts.DeleteDraftAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            return error is null ? McpToolResult.Ok(new ActionDone("The draft was deleted.", applicationId)) : McpToolResult.Lookup(error, statusCode);
        });

    [McpServerTool(Name = "delete_application_document", Title = "Smazat dokument přihlášky", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ActionDone))]
    [Description("Deletes a document uploaded for an application: a parent deletes one of an application that is not sent yet, an organizer one that the organizer uploaded on behalf of the "
        + "parent. This cannot be taken back: ask the user first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> DeleteApplicationDocument(
        ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, [Description("Id of the document.")] Guid documentId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("ApplicationDocument", documentId);
            var (error, statusCode) = caller.Role == UserRole.Organizer
                ? await documents.DeleteDocumentUploadedOnBehalfAsync(applicationId, documentId, caller.UserId, caller.IsAdmin, cancellationToken)
                : await documents.DeleteDraftDocumentAsync(applicationId, documentId, caller.UserId, caller.IsAdmin, cancellationToken);
            return error is null ? McpToolResult.Ok(new ActionDone("The document was deleted.", documentId)) : McpToolResult.Lookup(error, statusCode);
        });

    [McpServerTool(Name = "delete_application_file", Title = "Smazat soubor přihlášky", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ActionDone))]
    [Description("Deletes a file attached to an application (a parent deletes one the parent added, an organizer one of the application's files). This cannot be taken back: ask the user first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> DeleteApplicationFile(
        ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, [Description("Id of the file.")] Guid fileId, CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("ApplicationFile", fileId);
            var (error, statusCode) = caller.Role == UserRole.Organizer
                ? await files.DeleteFileAsync(applicationId, fileId, caller.UserId, caller.IsAdmin, cancellationToken)
                : await files.DeleteByParentAsync(applicationId, fileId, caller.UserId, caller.IsAdmin, cancellationToken);
            return error is null ? McpToolResult.Ok(new ActionDone("The file was deleted.", fileId)) : McpToolResult.Lookup(error, statusCode);
        });

    [McpServerTool(Name = "reuse_document", Title = "Použít dokument z dřívější přihlášky", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = true, UseStructuredContent = true,
        OutputSchemaType = typeof(DocumentReused))]
    [Description("Uses a document of an earlier application of the parent again for a required document of this application: the file is copied as a new document of this application and waits for "
        + "the review of the organizer like an upload (the parent gets the confirmation e-mail of the event when the application is already sent). Only a document offered by list_reusable_documents "
        + "works: the same parent, the same child, the same type, and valid on the last day of this event. The assistant never uploads a file and never sets an issue date, the copy keeps the one of "
        + "the document it came from. Use it only on the explicit instruction of the parent." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> ReuseDocument(
        ClaimsPrincipal user,
        [Description("Id of the application the document is wanted for.")] Guid applicationId,
        [Description("Id of the required document of the event it is for (list_camp_required_documents, list_reusable_documents).")] Guid requiredDocumentId,
        [Description("Id of the document of the earlier application (sourceDocumentId of list_reusable_documents).")] Guid sourceDocumentId,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            McpAudit.Target("Application", applicationId);
            var answer = await documents.ReuseDocumentAsync(applicationId, caller.UserId, requiredDocumentId, sourceDocumentId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, r => new DocumentReused(r.DocumentId, r.ApplicationId, r.RequiredDocumentId, r.FileName, r.Status, r.IssuedOn, r.Validity,
                "The document was copied and waits for the review of the organizer."));
        });
}
