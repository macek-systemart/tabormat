using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>What a tool that only did something tells: a sentence for the model and the id of the thing, where there is one.</summary>
public sealed record ActionDone(string Message, Guid? Id = null);

/// <summary>Whether the registration of an event is open.</summary>
public sealed record RegistrationState(Guid CampId, bool IsRegistrationOpen);

/// <summary>
/// The events of the organizer and what belongs to them, changed (D-108, D-120, D-121): the opening of the registration, the removal of an event, its required documents and custom questions
/// as far as they carry no text and no value of the caller, and the removal of a custom e-mail template. <b>No text that parents or the public read is written here</b> (the name, the description,
/// the place and the web of an event, the label and the options of a question, the name of a document, the text of an e-mail template, the template of a number): a text of an assistant would reach
/// them in the next call, the opening of the registration or the next mail, without a person looking at it (D-120, fourth correction round). <b>Nor is a value whose range the caller chooses freely
/// (a number, a date)</b>: the price, the capacity, the ages and the dates of an event, the position and the limits of a question, the next number of an invoice are shown to the public and to
/// every family as they stand, in the page of the event, in the e-mails and in the PDF of an invoice (D-121, fifth correction round). Those are written in the Tabormat app; an assistant's proposal of
/// them is a <c>propose_…</c> tool of <see cref="ProposalTools"/> (D-123). What the tools also leave to the application: the address for incoming mail and the terms text of an event, because they decide who the parents
/// write to and what they agree to (R3). Every update is partial: what the call does not send stays as it is (a read of the current state, the change laid over it and the same service as the
/// application used), because the services replace a whole object and a field left out would be wiped. Organizers only; the organizer is the user of the grant, and the services check that every id
/// belongs to that organizer.
/// </summary>
[McpServerToolType]
public sealed class CampWriteTools(
    ICampService camps, ICustomFieldService customFields, ICampRequiredDocumentService requiredDocuments, ICampEmailTemplateService emailTemplates, McpToolHost host)
{
    /// <summary>
    /// The not-found answer when the event is not the caller's (a foreign one and one that does not exist are told in the same words), or null when it is. The detail of an event is
    /// public (a parent reads it), so that it can be read says nothing: the organizer of the event has to be the caller's.
    /// </summary>
    private async Task<CallToolResult?> NotOwnCampAsync(Guid campId, McpCaller caller, Guid organizerId, CancellationToken cancellationToken)
    {
        var (detail, error, status) = await camps.GetCampDetailAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken);
        if (detail is null)
        {
            return McpToolResult.Lookup(error, status == StatusCodes.Status403Forbidden ? StatusCodes.Status404NotFound : status);
        }

        return detail.OrganizerId == organizerId || caller.IsAdmin ? null : McpToolResult.Lookup(null, StatusCodes.Status404NotFound);
    }

    internal static CustomFieldDefinition Map(CustomFieldResponse f) => new(f.Id, f.FieldType, f.Label, f.Description, f.IsRequired, f.IsSensitive, f.SortOrder,
        f.Options?.Select(o => new FieldOption(o.Value, o.Label, o.IsActive)).ToArray());

    internal static RequiredDocumentView Map(RequiredDocumentResponse d) => new(d.Id, d.Name, d.Description, d.DocumentType, d.SubmissionRequired, d.AllowedFileTypes, d.ValidityMonths, d.RequiresIssueDate, d.RequiresOriginal);

    [McpServerTool(Name = "delete_camp", Title = "Smazat akci", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ActionDone))]
    [Description("Deletes an event of the organizer. The service refuses it while the event has applications that are not cancelled. This cannot be taken back: ask the user first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> DeleteCamp(ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, _) =>
        {
            McpAudit.Target("Camp", campId);
            var (error, statusCode) = await camps.DeleteCampAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken);
            return error is null ? McpToolResult.Ok(new ActionDone("The event was deleted.", campId)) : McpToolResult.Lookup(error, statusCode);
        }, cancellationToken);

    [McpServerTool(Name = "set_camp_registration_open", Title = "Otevřít nebo zavřít přihlášky", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(RegistrationState))]
    [Description("Opens or closes the registration of an event. Opening checks the same conditions as the application (the privacy policy and the consent texts are filled in): "
        + "get_registration_readiness tells what is missing.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> SetCampRegistrationOpen(
        ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, [Description("true opens the registration, false closes it.")] bool open, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, _) =>
        {
            McpAudit.Target("Camp", campId);
            var answer = await camps.ToggleRegistrationAsync(campId, caller.UserId, caller.IsAdmin, new ToggleRegistrationRequest { IsOpen = open }, cancellationToken);
            return McpToolResult.From(answer, r => new RegistrationState(r.CampId, r.IsRegistrationOpen));
        }, cancellationToken);

    // ----- custom questions -----

    /// <summary>What an AI client is told when it tries to turn the sensitivity of a question off: only the organizer does that, in the application (D-120).</summary>
    internal const string SensitivityOffText = "Citlivost otázky lze vypnout jen v aplikaci Tabormat.";

    /// <summary>
    /// The request of an update of a custom question: the current question with what the call sends laid over it. A flag the call omits keeps its current value (<c>IsSensitive</c> is
    /// sent explicitly, so the service never reads "not sent" as "false"). Sensitivity only ever goes on here (D-120): a question that is sensitive stays so, because turning it off would show
    /// the answers of the parents to every AI client that may read them. The label, the help text, the options, the pattern, the file types, the position and the limits (a length, a value, a day,
    /// a count, a size) are what the parents read in the form or in its error messages, so the call does not carry them: the current ones are given back to the service, which replaces the whole
    /// question (the options as the current active ones, in order). A number or a date the caller chooses freely reaches every parent as it stands (D-121).
    /// </summary>
    internal static UpdateCustomFieldRequest BuildFieldUpdate(CustomFieldResponse current, bool? isRequired, bool? isSensitive, bool clearDescription) => new()
    {
        Label = current.Label,
        Description = clearDescription ? null : current.Description,
        IsRequired = isRequired ?? current.IsRequired,
        IsSensitive = current.IsSensitive || isSensitive == true,
        // Whether a parent may change the answer after sending is the organizer's switch in the app (D-143): it widens what parents may do, so a call keeps what is stored.
        EditableAfterSubmit = current.EditableAfterSubmit,
        SortOrder = current.SortOrder,
        ValidationMinLength = current.ValidationMinLength,
        ValidationMaxLength = current.ValidationMaxLength,
        ValidationRegex = current.ValidationRegex,
        ValidationMinValue = current.ValidationMinValue,
        ValidationMaxValue = current.ValidationMaxValue,
        ValidationMinDate = current.ValidationMinDate,
        ValidationMaxDate = current.ValidationMaxDate,
        ValidationMaxSelectCount = current.ValidationMaxSelectCount,
        ValidationAllowedFileTypes = current.ValidationAllowedFileTypes,
        ValidationMaxFileSizeMB = current.ValidationMaxFileSizeMB,
        Options = current.Options?.Where(o => o.IsActive).OrderBy(o => o.SortOrder)
            .Select((o, i) => new CustomFieldOptionDto { Value = o.Value, Label = o.Label, SortOrder = i }).ToList(),
    };

    [McpServerTool(Name = "update_camp_custom_field", Title = "Upravit vlastní pole", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(CustomFieldDefinition))]
    [Description("Changes a custom question of an event: whether the parent must answer and whether the answers are hidden from AI assistants (unless the organizer allowed AI access to all data). "
        + "Send only what changes: what you leave out stays as it is, including isSensitive. The type of a question cannot be changed. "
        + "isSensitive can only be turned on here: turning it off is done in the Tabormat app (a call with isSensitive=false for a sensitive question is refused). "
        + "The question itself, its help text, its options, its pattern, its file types, its position and its limits (length, value, day, count, size) are what the parents read in the form: this tool does not write them, propose_custom_field proposes them and the organizer uses the proposal in the Tabormat app." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> UpdateCampCustomField(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Id of the question.")] Guid fieldId,
        [Description("true to remove the help text.")] bool? clearDescription = null,
        [Description("Whether the parent must answer.")] bool? isRequired = null,
        [Description("true hides the answers from AI assistants unless the organizer allowed AI access to all data; false is refused for a question that is sensitive (the organizer turns it off in the app).")] bool? isSensitive = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            McpAudit.Target("CustomField", fieldId);
            // The event has to be the organizer's before anything about its fields is read or said (A1): the definitions are readable by others while the registration is open,
            // and a refusal about the sensitivity of a field of somebody else's event would tell what the field is.
            if (await NotOwnCampAsync(campId, caller, organizerId, cancellationToken) is { } notOwn)
            {
                return notOwn;
            }

            var (current, readError, readStatus) = await customFields.GetByIdAsync(campId, fieldId, caller.UserId, caller.IsAdmin, cancellationToken);
            if (current is null)
            {
                return McpToolResult.Lookup(readError, readStatus);
            }

            if (isSensitive == false && current.IsSensitive)
            {
                return McpToolResult.Failure(SensitivityOffText, StatusCodes.Status400BadRequest);
            }

            var request = BuildFieldUpdate(current, isRequired, isSensitive, clearDescription == true);
            if (McpInputValidator.Validate(request) is { } invalid)
            {
                return McpToolResult.Error(invalid);
            }

            // onlyTurnSensitivityOn: the check above reads the flag early; the service keeps a flag that is on under the save itself (A5).
            return McpToolResult.From(await customFields.UpdateAsync(campId, fieldId, caller.UserId, caller.IsAdmin, request, onlyTurnSensitivityOn: true, cancellationToken: cancellationToken), Map);
        }, cancellationToken);


    [McpServerTool(Name = "delete_camp_custom_field", Title = "Smazat vlastní pole", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ActionDone))]
    [Description("Deletes a custom question of an event together with the answers to it. This cannot be taken back: ask the user first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> DeleteCampCustomField(
        ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, [Description("Id of the question.")] Guid fieldId, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, _) =>
        {
            McpAudit.Target("CustomField", fieldId);
            var (error, statusCode) = await customFields.DeleteAsync(campId, fieldId, caller.UserId, caller.IsAdmin, cancellationToken);
            return error is null ? McpToolResult.Ok(new ActionDone("The question was deleted.", fieldId)) : McpToolResult.Lookup(error, statusCode);
        }, cancellationToken);

    // ----- required documents -----

    [McpServerTool(Name = "update_camp_required_document", Title = "Upravit požadovaný dokument", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(RequiredDocumentView))]
    [Description("Changes a document an event requires: the kind, whether the application cannot be sent without it and the file types accepted. Send only what changes: what you leave out stays as it is "
        + "(clearDescription=true removes the description). The name and the description of the document are texts the parents read: this tool does not write them, propose_required_document proposes them and the organizer uses the proposal in the Tabormat app. "
        + "The validity in months, the issue date and the original are not changed here either (they stay as they are): propose_required_document proposes them." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> UpdateCampRequiredDocument(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Id of the required document.")] Guid documentId,
        [Description("true to remove the description.")] bool? clearDescription = null,
        [Description("The kind of document.")] DocumentType? documentType = null,
        [Description("Whether the application cannot be sent without it.")] bool? submissionRequired = null,
        [Description("The file types accepted; replaces the current list.")] string[]? allowedFileTypes = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            McpAudit.Target("RequiredDocument", documentId);
            if (await NotOwnCampAsync(campId, caller, organizerId, cancellationToken) is { } notOwn)
            {
                return notOwn;
            }

            var (all, readError, readStatus) = await requiredDocuments.GetByCampIdAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken);
            if (all is null)
            {
                return McpToolResult.Lookup(readError, readStatus);
            }

            if (all.FirstOrDefault(d => d.Id == documentId) is not { } current)
            {
                return McpToolResult.Lookup(null, StatusCodes.Status404NotFound);
            }

            var request = new UpdateRequiredDocumentRequest
            {
                Name = current.Name,
                Description = clearDescription == true ? null : current.Description,
                DocumentType = documentType ?? current.DocumentType,
                SubmissionRequired = submissionRequired ?? current.SubmissionRequired,
                AllowedFileTypes = allowedFileTypes ?? current.AllowedFileTypes,
                // What this tool does not take stays as the organizer set it: the validity, the issue date and the original (W1) stand in what the parent is told and are proposed, never overwritten by a change of the kind.
                ValidityMonths = current.ValidityMonths,
                RequiresIssueDate = current.RequiresIssueDate,
                RequiresOriginal = current.RequiresOriginal,
            };
            if (McpInputValidator.Validate(request) is { } invalid)
            {
                return McpToolResult.Error(invalid);
            }

            return McpToolResult.From(await requiredDocuments.UpdateAsync(campId, documentId, caller.UserId, caller.IsAdmin, request, cancellationToken), Map);
        }, cancellationToken);


    [McpServerTool(Name = "delete_camp_required_document", Title = "Smazat požadovaný dokument", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ActionDone))]
    [Description("Deletes a required document of an event; the files parents uploaded for it go with it. This cannot be taken back: ask the user first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> DeleteCampRequiredDocument(
        ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, [Description("Id of the required document.")] Guid documentId, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, _) =>
        {
            McpAudit.Target("RequiredDocument", documentId);
            var (error, statusCode) = await requiredDocuments.DeleteAsync(campId, documentId, caller.UserId, caller.IsAdmin, cancellationToken);
            return error is null ? McpToolResult.Ok(new ActionDone("The required document was deleted.", documentId)) : McpToolResult.Lookup(error, statusCode);
        }, cancellationToken);

    // ----- e-mail templates (the text of one is written in the app; what is here is the return to the default text) -----

    [McpServerTool(Name = "delete_camp_email_template", Title = "Smazat vlastní e-mailovou šablonu", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ActionDone))]
    [Description("Deletes the custom version of an e-mail template of an event, so the event sends the default text again. The text of a template is not written here: propose_event_email_template proposes it and the organizer uses the proposal in the Tabormat app.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> DeleteCampEmailTemplate(
        ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, [Description("Code of the template.")] string templateCode, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, _) =>
        {
            McpAudit.Target("Camp", campId);
            if (McpToolHost.CheckText(templateCode, "templateCode", 60) is { } tooLong)
            {
                return McpToolResult.Error(tooLong);
            }

            var (error, statusCode) = await emailTemplates.DeleteAsync(campId, templateCode, caller.UserId, caller.IsAdmin, cancellationToken);
            return error is null ? McpToolResult.Ok(new ActionDone("The custom template was deleted.", campId)) : McpToolResult.Lookup(error, statusCode);
        }, cancellationToken);
}
