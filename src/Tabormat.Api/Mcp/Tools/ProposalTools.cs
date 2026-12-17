using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Api.Mcp.Proposals;
using Tabormat.Api.Mcp.Proposals.Kinds;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>
/// What a tool that proposes did: it saved a proposal, which waits for the organizer and changed nothing, or (<see cref="Applied"/>, only when the organizer turned on the automatic use of
/// proposals) which was used at once; <see cref="Link"/> is the page of the app where its target is.
/// </summary>
public sealed record ProposalSaved(Guid ProposalId, bool Applied, string? Link, string Note);

/// <summary>
/// The tools with which an organizer's assistant proposes what it may not write itself (D-123, B-413): the texts that parents and the public read, the values of a free range (a price, a
/// capacity, a date), the numbers of invoices, a payment. A proposal is saved in the app and <b>nothing changes</b>: the organizer reads the difference against the present state and a preview
/// of the text as the recipient receives it, and uses it (the service and the validation of the REST call, a JWT of the user) or throws it away. So nothing an assistant wrote reaches a parent or
/// the public before a step of a person in the app, in any sequence of calls (D-120, fourth correction round; D-121). One tool per kind of proposal; organizers only. The one exception is the
/// choice of the owner of the instance "Návrhy AI použít automaticky" (off by default, <see cref="McpProposalService"/>): then a proposal that sets only texts and has no warning is used at once,
/// never money, numbers, dates, invoices, a draft of a message, a new event, the date of a document, the profile of the organization or the questions and required documents of the application.
/// </summary>
[McpServerToolType]
public sealed class ProposalTools(McpProposalService proposals, IMcpAuditService audit, IBulkEmailService bulk, McpWriteGuard guard, McpToolHost host, McpInstanceState instance)
{
    /// <summary>
    /// The end of the description of every tool whose proposal may be used automatically (not money, invoices, the draft of a bulk e-mail, a new event, the date of a document, the profile of
    /// the organization or the questions and required documents of the application): static, the same whatever the owner chose, so the list of the tools never changes with the setting.
    /// </summary>
    private const string AutoApplySentence = " Only when the organizer turned on the automatic use of proposals is a proposal that sets only texts and has no warning applied at once, and the result says so "
        + "(applied: true, with a link); a price, a number, a date or a switch always waits in the app. Tell the organizer which of the two happened.";

    private const string ProposalSentence = "Nothing was changed. The proposal waits in the Tabormat app (\"AI asistent\" and the page it concerns) as \"Návrh od AI asistenta\": the organizer sees the difference "
        + "against the present state and a preview as the recipient would read it, and uses the proposal with one click or throws it away. Tell the organizer that it waits there.";

    private const string DraftSentence = "Nothing was sent. The draft waits in the Tabormat app (\"AI asistent\", and the participants of the event) as \"Koncept od AI asistenta\": the organizer reads the text and the "
        + "recipients as a parent would, edits it and sends it himself with \"Upravit a odeslat\", or throws it away. No parent gets anything until then. Tell the organizer that it waits there.";

    private const string AppliedSentence = "The organizer turned on the automatic use of proposals, and this proposal had no warning, so it was applied at once: the change is made in Tabormat. "
        + "Tell the organizer what changed and where (the link); it is listed under \"AI asistent\" as used automatically.";

    /// <summary>The sentence of a proposal that waits although the automatic use is on: why it was not applied, by the codes of the reasons.</summary>
    private static string WaitingSentence(IReadOnlyList<string> reasons) =>
        $"The proposal was not applied automatically ({string.Join(", ", reasons)}), so it waits for the organizer. " + ProposalSentence;

    private async Task<CallToolResult> SaveAsync(McpCaller caller, string kind, string targetType, Guid? targetId, JsonObject delta, CancellationToken cancellationToken, string note = ProposalSentence)
    {
        McpAudit.Target(targetType, targetId);
        var clientName = await audit.ClientNameAsync(caller.GrantId, cancellationToken);
        var autoApply = (await instance.GetAsync(cancellationToken)).AutoApplyProposals;
        var (outcome, error, status) = await proposals.ProposeAsync(caller, clientName, kind, targetId, delta, autoApply, cancellationToken);
        if (outcome is null)
        {
            return McpToolResult.Lookup(error, status);
        }

        if (outcome.Applied)
        {
            McpAudit.Note(McpAuditReasons.AutoApplied);
            return McpToolResult.Ok(new ProposalSaved(outcome.Proposal.Id, true, outcome.Link, AppliedSentence));
        }

        McpAudit.Note(McpAuditReasons.Proposal);
        return McpToolResult.Ok(new ProposalSaved(outcome.Proposal.Id, false, outcome.Link,
            outcome.PendingReasons.Count > 0 && note == ProposalSentence ? WaitingSentence(outcome.PendingReasons) : note));
    }

    private Task<CallToolResult> ProposeAsync(ClaimsPrincipal user, string kind, string targetType, Guid targetId, JsonObject delta, CancellationToken cancellationToken) =>
        host.RunAsOrganizerAsync(user, (caller, _) => SaveAsync(caller, kind, targetType, targetId, delta, cancellationToken), cancellationToken);

    /// <summary>The values a call sent: what it left out is not in the proposal and so stays as it is; a call that sends nothing proposes nothing.</summary>
    private static JsonObject Delta(params (string Name, JsonNode? Value)[] values)
    {
        var delta = new JsonObject();
        foreach (var (name, value) in values)
        {
            if (value is not null)
            {
                delta[name] = value;
            }
        }

        return delta;
    }

    /// <summary>
    /// Writes the names in <c>clear</c> into the proposal as an explicit empty value (a null: <see cref="Delta"/> would leave it out), so a value can be emptied as well as set; or the text for the model
    /// when a name is none of the <paramref name="clearable"/> optional values or is also sent with a value. The name is not echoed: it is what the model sent.
    /// </summary>
    private static CallToolResult? ApplyClear(JsonObject delta, IEnumerable<string>? clear, IReadOnlyCollection<string> clearable)
    {
        foreach (var name in clear ?? [])
        {
            var known = clearable.FirstOrDefault(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
            if (known is null)
            {
                return McpToolResult.Error($"Neplatný vstup: některý název ve výčtu clear nelze vymazat. Lze vymazat: {string.Join(", ", clearable)}.");
            }

            if (delta.ContainsKey(known))
            {
                return McpToolResult.Error($"Neplatný vstup: pole „{known}“ je zároveň zadané s hodnotou a ve výčtu clear.");
            }

            delta[known] = null;
        }

        return null;
    }

    /// <summary>The optional values of an event that a proposal may empty.</summary>
    private static readonly string[] ClearableEventFields = ["description", "websiteUrl", "location", "minAge", "maxAge", "registrationOpenFrom", "registrationOpenTo", "termsText"];

    /// <summary>The optional values of the profile of an organizer that a proposal may empty (the name and the contact e-mail are not optional).</summary>
    private static readonly string[] ClearableProfileFields = ["shortName", "website", "contactPhone"];

    private static JsonNode? Text(string? value) => value is null ? null : JsonValue.Create(value);

    private static JsonNode? Number(int? value) => value is null ? null : JsonValue.Create(value.Value);

    private static JsonNode? Number(decimal? value) => value is null ? null : JsonValue.Create(value.Value);

    private static JsonNode? Flag(bool? value) => value is null ? null : JsonValue.Create(value.Value);

    private static JsonNode? Items(IEnumerable<string>? values) => values is null ? null : new JsonArray([.. values.Select(v => (JsonNode?)JsonValue.Create(v))]);

    private static JsonNode? Names(IEnumerable<Guid>? values) => values is null ? null : new JsonArray([.. values.Select(v => (JsonNode?)JsonValue.Create(v.ToString()))]);

    /// <summary>A date argument as a value of the proposal, or the text for the model when it is not a date.</summary>
    private static (JsonNode? Value, CallToolResult? Refusal) Day(string? text, string name)
    {
        var (value, error) = McpToolHost.ParseDate(text, name);
        return error is not null ? (null, McpToolResult.Error(error)) : (value is null ? null : JsonValue.Create(value.Value), null);
    }

    [McpServerTool(Name = "propose_event_parent_info", Title = "Navrhnout informace pro rodiče", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes the information for parents of an event: what to bring, when and where to come, the contact during the event. It is HTML of the editor (paragraphs p, lists ul/ol/li, "
        + "strong, em, u, a, br, h3). This tool does not change the event by itself: the proposal is saved in the app, where the organizer sees the difference against the present text and a preview exactly as parents "
        + "will read it, and uses it or throws it away; until then parents see nothing new. Every call is a new proposal; an old one is not replaced." + AutoApplySentence + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ProposeEventParentInfo(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("The information as HTML, 1 to 50000 characters.")] string html,
        CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(html)
            ? Task.FromResult(McpToolResult.Error("Neplatný vstup: html je prázdné. Informace pro rodiče se odstraní v aplikaci."))
            : ProposeAsync(user, CampParentInfoProposalKind.Code, "Camp", campId, new JsonObject { ["html"] = html }, cancellationToken);

    // ----- the event -----

    [McpServerTool(Name = "propose_event_change", Title = "Navrhnout změnu akce", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes a change of an event: its name, type, description, place, web, price, capacity, ages, dates, the switches (whether the application asks for the birth number, whether the public page shows "
        + "the capacity, whether the parent must agree to the terms), the text of the terms and the waitlist (whether a full event takes substitutes, how many days an offered place is kept). Send only what changes; to empty an optional value name it in clear. This tool does not change the event by itself: the proposal is saved in the app, "
        + "where the organizer sees the difference against the present values and uses it or throws it away; until then nobody sees anything new. Every call is a new proposal." + AutoApplySentence + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public async Task<CallToolResult> ProposeEventChange(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("The name, 2 to 120 characters.")] string? name = null,
        [Description("The description, at most 2000 characters.")] string? description = null,
        [Description("The place, at most 120 characters.")] string? location = null,
        [Description("The web of the event (an address with https://).")] string? websiteUrl = null,
        [Description("The price in CZK, 0 or more.")] decimal? price = null,
        [Description("The capacity, 1 or more.")] int? capacity = null,
        [Description("The lowest age, 0 to 99.")] int? minAge = null,
        [Description("The highest age, 0 to 99.")] int? maxAge = null,
        [Description("The first day, YYYY-MM-DD.")] string? startDate = null,
        [Description("The last day, YYYY-MM-DD.")] string? endDate = null,
        [Description("The first day the registration may be opened by itself, YYYY-MM-DD.")] string? registrationOpenFrom = null,
        [Description("The last day of the registration, YYYY-MM-DD.")] string? registrationOpenTo = null,
        [Description("The type of the event: Camp (Tábor), Training (Soustředění) or Other (Jiná akce).")] EventType? eventType = null,
        [Description("Whether the application asks for the birth number of the child. It is only this switch: an assistant never writes a birth number.")] bool? requireBirthNumber = null,
        [Description("Whether the public page of the event shows the occupancy and the capacity.")] bool? showCapacity = null,
        [Description("Whether the parent must agree to the terms of the event when applying (the text of the terms is termsText).")] bool? termsEnabled = null,
        [Description("The text of the terms the parent agrees to, at most 10000 characters. The organizer always applies it himself, even with the automatic use of proposals on.")] string? termsText = null,
        [Description("Whether a full event takes applications as waiting ones (substitutes); without it a full event takes no more applications.")] bool? allowWaitlist = null,
        [Description("How many days an offered place is kept for a substitute, 1 to 14.")] int? waitlistOfferDays = null,
        [Description("Names of the optional values to empty: description, websiteUrl, location, minAge, maxAge, registrationOpenFrom, registrationOpenTo, termsText. A value is either set or emptied, not both.")] string[]? clear = null,
        CancellationToken cancellationToken = default)
    {
        var (start, r1) = Day(startDate, nameof(startDate));
        var (end, r2) = Day(endDate, nameof(endDate));
        var (from, r3) = Day(registrationOpenFrom, nameof(registrationOpenFrom));
        var (to, r4) = Day(registrationOpenTo, nameof(registrationOpenTo));
        if ((r1 ?? r2 ?? r3 ?? r4) is { } refusal)
        {
            return refusal;
        }

        var delta = Delta(("name", Text(name)), ("eventType", eventType is null ? null : JsonValue.Create(eventType.Value.ToString())), ("description", Text(description)), ("location", Text(location)),
            ("websiteUrl", Text(websiteUrl)), ("price", Number(price)), ("capacity", Number(capacity)), ("minAge", Number(minAge)), ("maxAge", Number(maxAge)), ("startDate", start), ("endDate", end),
            ("registrationOpenFrom", from), ("registrationOpenTo", to), ("showCapacity", Flag(showCapacity)), ("requireBirthNumber", Flag(requireBirthNumber)), ("termsEnabled", Flag(termsEnabled)),
            ("termsText", Text(termsText)), ("allowWaitlist", Flag(allowWaitlist)), ("waitlistOfferDays", Number(waitlistOfferDays)));
        if (ApplyClear(delta, clear, ClearableEventFields) is { } invalidClear)
        {
            return invalidClear;
        }

        return await ProposeAsync(user, CampUpdateProposalKind.Code, "Camp", campId, delta, cancellationToken);
    }

    [McpServerTool(Name = "propose_new_event", Title = "Navrhnout novou akci", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes a new event. This tool does not create the event by itself: the proposal is saved in the app, where the organizer sees what would be created and creates it with one click or throws the proposal away. "
        + "Every call is a new proposal." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public async Task<CallToolResult> ProposeNewEvent(
        ClaimsPrincipal user,
        [Description("The name, 2 to 120 characters.")] string name,
        [Description("The first day, YYYY-MM-DD.")] string startDate,
        [Description("The last day, YYYY-MM-DD.")] string endDate,
        [Description("The capacity, 1 or more.")] int capacity,
        [Description("The price in CZK, 0 or more.")] decimal price,
        [Description("The description, at most 2000 characters.")] string? description = null,
        [Description("The place, at most 120 characters.")] string? location = null,
        [Description("The web of the event (an address with https://).")] string? websiteUrl = null,
        [Description("The lowest age, 0 to 99.")] int? minAge = null,
        [Description("The highest age, 0 to 99.")] int? maxAge = null,
        [Description("The first day of the registration, YYYY-MM-DD.")] string? registrationOpenFrom = null,
        [Description("The last day of the registration, YYYY-MM-DD.")] string? registrationOpenTo = null,
        [Description("The type of the event: Camp (Tábor, the default), Training (Soustředění) or Other (Jiná akce).")] EventType? eventType = null,
        [Description("Whether the application asks for the birth number of the child (the default is yes). It is only this switch: an assistant never writes a birth number.")] bool? requireBirthNumber = null,
        [Description("Whether the public page of the event shows the occupancy and the capacity (the default is no).")] bool? showCapacity = null,
        [Description("Whether the parent must agree to the terms of the event when applying (the default is no; the text of the terms is termsText).")] bool? termsEnabled = null,
        [Description("The text of the terms the parent agrees to, at most 10000 characters.")] string? termsText = null,
        [Description("Whether a full event takes applications as waiting ones (substitutes; the default is yes).")] bool? allowWaitlist = null,
        [Description("How many days an offered place is kept for a substitute, 1 to 14 (the default is 7).")] int? waitlistOfferDays = null,
        CancellationToken cancellationToken = default)
    {
        var (start, r1) = Day(startDate, nameof(startDate));
        var (end, r2) = Day(endDate, nameof(endDate));
        var (from, r3) = Day(registrationOpenFrom, nameof(registrationOpenFrom));
        var (to, r4) = Day(registrationOpenTo, nameof(registrationOpenTo));
        if ((r1 ?? r2 ?? r3 ?? r4) is { } refusal)
        {
            return refusal;
        }

        var delta = Delta(("name", Text(name)), ("eventType", eventType is null ? null : JsonValue.Create(eventType.Value.ToString())), ("description", Text(description)), ("location", Text(location)),
            ("websiteUrl", Text(websiteUrl)), ("price", Number(price)), ("capacity", Number(capacity)), ("minAge", Number(minAge)), ("maxAge", Number(maxAge)), ("startDate", start), ("endDate", end),
            ("registrationOpenFrom", from), ("registrationOpenTo", to), ("showCapacity", Flag(showCapacity)), ("requireBirthNumber", Flag(requireBirthNumber)), ("termsEnabled", Flag(termsEnabled)),
            ("termsText", Text(termsText)), ("allowWaitlist", Flag(allowWaitlist)), ("waitlistOfferDays", Number(waitlistOfferDays)));
        return await host.RunAsOrganizerAsync(user, (caller, _) => SaveAsync(caller, CampCreateProposalKind.Code, "Camp", null, delta, cancellationToken), cancellationToken);
    }

    [McpServerTool(Name = "propose_custom_field", Title = "Navrhnout vlastní otázku", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes a custom question of an event: a new one (without fieldId; fieldType and label are needed) or a change of an existing one (with fieldId; send only what changes): its text, help, options, limits and position. "
        + "This tool does not change the questions by itself: the proposal is saved in the app, where the organizer sees the difference and uses it or throws it away; until then parents see nothing new. "
        + "It is never applied automatically, even when the organizer turned on the automatic use of proposals: what the application asks parents is decided by a person." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public async Task<CallToolResult> ProposeCustomField(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Id of the question to change; leave it out to propose a new question.")] Guid? fieldId = null,
        [Description("The type of a new question: ShortText, LongText, Number, Date, Select, MultiSelect, Checkbox or File.")] CustomFieldType? fieldType = null,
        [Description("The text of the question, 1 to 100 characters.")] string? label = null,
        [Description("The help text, at most 500 characters.")] string? description = null,
        [Description("true to remove the help text (instead of description).")] bool? clearDescription = null,
        [Description("A new question only: whether the parent must answer.")] bool? isRequired = null,
        [Description("A new question only: whether the answers are hidden from AI assistants unless the organizer allowed AI access to all data.")] bool? isSensitive = null,
        [Description("The position of the question.")] int? sortOrder = null,
        [Description("The options of a choice, as their labels in the order the parent sees them.")] string[]? options = null,
        [Description("The shortest answer, in characters.")] int? validationMinLength = null,
        [Description("The longest answer, in characters.")] int? validationMaxLength = null,
        [Description("A pattern the answer must match (a regular expression).")] string? validationRegex = null,
        [Description("The smallest number.")] decimal? validationMinValue = null,
        [Description("The largest number.")] decimal? validationMaxValue = null,
        [Description("The earliest date, YYYY-MM-DD.")] string? validationMinDate = null,
        [Description("The latest date, YYYY-MM-DD.")] string? validationMaxDate = null,
        [Description("The most options a parent may choose.")] int? validationMaxSelectCount = null,
        [Description("The file extensions that may be uploaded (.pdf).")] string[]? validationAllowedFileTypes = null,
        [Description("The largest file in MB.")] int? validationMaxFileSizeMB = null,
        CancellationToken cancellationToken = default)
    {
        var (minDate, r1) = Day(validationMinDate, nameof(validationMinDate));
        var (maxDate, r2) = Day(validationMaxDate, nameof(validationMaxDate));
        if ((r1 ?? r2) is { } refusal)
        {
            return refusal;
        }

        var delta = Delta(("fieldId", fieldId is null ? null : JsonValue.Create(fieldId.Value.ToString())), ("fieldType", fieldType is null ? null : JsonValue.Create(fieldType.Value.ToString())), ("label", Text(label)),
            ("description", Text(description)), ("isRequired", Flag(isRequired)), ("isSensitive", Flag(isSensitive)), ("sortOrder", Number(sortOrder)), ("options", Items(options)),
            ("validationMinLength", Number(validationMinLength)), ("validationMaxLength", Number(validationMaxLength)), ("validationRegex", Text(validationRegex)),
            ("validationMinValue", Number(validationMinValue)), ("validationMaxValue", Number(validationMaxValue)), ("validationMinDate", minDate), ("validationMaxDate", maxDate),
            ("validationMaxSelectCount", Number(validationMaxSelectCount)), ("validationAllowedFileTypes", Items(validationAllowedFileTypes)), ("validationMaxFileSizeMB", Number(validationMaxFileSizeMB)));
        if (clearDescription == true && ApplyClear(delta, ["description"], ["description"]) is { } invalidClear)
        {
            return invalidClear;
        }

        if (fieldId is not null)
        {
            // An update does not set the type, the obligation or the sensitivity: they stay as the organizer has them.
            delta.Remove("fieldType");
            delta.Remove("isRequired");
            delta.Remove("isSensitive");
        }

        return await ProposeAsync(user, fieldId is null ? CustomFieldCreateProposalKind.Code : CustomFieldUpdateProposalKind.Code, "Camp", campId, delta, cancellationToken);
    }

    [McpServerTool(Name = "propose_required_document", Title = "Navrhnout požadovaný dokument", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes a required document of an event: a new one (without documentId; name is needed) or a change of the name, the description, the validity and the paper original of an existing one (with documentId). "
        + "This tool does not change the documents by itself: the proposal is saved in the app, where the organizer sees it and uses it or throws it away; until then parents see nothing new. "
        + "It is never applied automatically, even when the organizer turned on the automatic use of proposals: what the application asks parents is decided by a person." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ProposeRequiredDocument(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Id of the document to change; leave it out to propose a new one.")] Guid? documentId = null,
        [Description("The name, 2 to 100 characters.")] string? name = null,
        [Description("The description, at most 500 characters.")] string? description = null,
        [Description("true to remove the description (instead of description).")] bool? clearDescription = null,
        [Description("A new document only: Jine or ZdravotniPosudek.")] DocumentType? documentType = null,
        [Description("A new document only: whether the parent has to upload it.")] bool? submissionRequired = null,
        [Description("A new document only: the file extensions that may be uploaded (.pdf).")] string[]? allowedFileTypes = null,
        [Description("How many months the document is valid from its issue date, 1 to 120 (a medical certificate: 24); the parent is told when a document ends its validity before the end of the event.")] int? validityMonths = null,
        [Description("true to remove the validity (instead of validityMonths).")] bool? clearValidity = null,
        [Description("Whether the parent enters the issue date when he uploads the document; always true when the document has a validity.")] bool? requiresIssueDate = null,
        [Description("Whether the organizer checks the paper original at the entry.")] bool? requiresOriginal = null,
        CancellationToken cancellationToken = default)
    {
        var delta = Delta(("documentId", documentId is null ? null : JsonValue.Create(documentId.Value.ToString())), ("name", Text(name)), ("description", Text(description)),
            ("documentType", documentType is null ? null : JsonValue.Create(documentType.Value.ToString())), ("submissionRequired", Flag(submissionRequired)), ("allowedFileTypes", Items(allowedFileTypes)),
            ("validityMonths", Number(validityMonths)), ("requiresIssueDate", Flag(requiresIssueDate)), ("requiresOriginal", Flag(requiresOriginal)));
        if (clearDescription == true && ApplyClear(delta, ["description"], ["description"]) is { } invalidClear)
        {
            return Task.FromResult(invalidClear);
        }

        if (clearValidity == true && ApplyClear(delta, ["validityMonths"], ["validityMonths"]) is { } invalidClearValidity)
        {
            return Task.FromResult(invalidClearValidity);
        }

        if (documentId is not null)
        {
            delta.Remove("documentType");
            delta.Remove("submissionRequired");
            delta.Remove("allowedFileTypes");
        }

        return ProposeAsync(user, documentId is null ? RequiredDocumentCreateProposalKind.Code : RequiredDocumentUpdateProposalKind.Code, "Camp", campId, delta, cancellationToken);
    }

    [McpServerTool(Name = "propose_document_issued_date", Title = "Navrhnout datum vystavení dokumentu", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes the issue date of an uploaded document of an application. The date decides whether the document is valid for the event, and with it what the parent is told (the validity ends before the end of "
        + "the event, the readiness of the application, the urge of a missing document), so this tool does not set it by itself: the proposal is saved in the app, where the organizer sees the date next to the document and sets it with one "
        + "click or throws it away. Propose only a date the organizer told you or one you read in the document itself (get_file_content, when it is available), never one you guessed." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public async Task<CallToolResult> ProposeDocumentIssuedDate(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("Id of the document (list_application_documents).")] Guid documentId,
        [Description("The day the document was issued, YYYY-MM-DD; not in the future.")] string issuedOn,
        CancellationToken cancellationToken = default)
    {
        var (day, refusal) = Day(issuedOn, nameof(issuedOn));
        if (refusal is not null)
        {
            return refusal;
        }

        if (day is null)
        {
            return McpToolResult.Error("Neplatný vstup: datum vystavení (issuedOn) je povinné.");
        }

        return await ProposeAsync(user, DocumentIssuedOnProposalKind.Code, "Application", applicationId,
            Delta(("documentId", JsonValue.Create(documentId.ToString())), ("issuedOn", day)), cancellationToken);
    }

    [McpServerTool(Name = "propose_transport_option", Title = "Navrhnout možnost dopravy", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes an option of transport of an event: a new one (without optionId; direction, name and time are needed) or a change of the name, the place or the hour of an existing one (with "
        + "optionId; the direction of an option does not change). This tool does not change the options by itself: the proposal is saved in the app, where the organizer sees it and uses it or throws it away; until then "
        + "parents see nothing new." + AutoApplySentence + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ProposeTransportOption(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Id of the option to change; leave it out to propose a new one.")] Guid? optionId = null,
        [Description("A new option only: Outbound (to the event, on its first day) or Return (home, on its last day).")] TransportDirection? direction = null,
        [Description("The name, 2 to 100 characters (Autobus z Prahy).")] string? name = null,
        [Description("The place, at most 200 characters.")] string? place = null,
        [Description("true to remove the place (instead of place).")] bool? clearPlace = null,
        [Description("The hour as HH:mm (07:30).")] string? time = null,
        CancellationToken cancellationToken = default)
    {
        var delta = Delta(("optionId", optionId is null ? null : JsonValue.Create(optionId.Value.ToString())), ("direction", direction is null ? null : JsonValue.Create(direction.Value.ToString())),
            ("name", Text(name)), ("place", Text(place)), ("time", Text(time)));
        if (clearPlace == true && ApplyClear(delta, ["place"], ["place"]) is { } invalidClear)
        {
            return Task.FromResult(invalidClear);
        }

        if (optionId is not null)
        {
            delta.Remove("direction");
        }

        return ProposeAsync(user, optionId is null ? TransportOptionCreateProposalKind.Code : TransportOptionUpdateProposalKind.Code, "Camp", campId, delta, cancellationToken);
    }

    [McpServerTool(Name = "propose_event_email_template", Title = "Navrhnout e-mailovou šablonu akce", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes the text of an e-mail template of an event (subject and body, with the variables of the template). This tool does not change the template by itself: the proposal is saved in the app, where the organizer "
        + "sees the difference and a preview as the parent would read it, and uses it or throws it away; until then the parents get the old text." + AutoApplySentence + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ProposeEventEmailTemplate(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("The code of the template (get_camp_email_template lists them).")] string templateCode,
        [Description("The subject, 1 to 200 characters.")] string? subject = null,
        [Description("The body, 1 to 10000 characters. It is plain text unless the template is in the HTML mode (isHtmlMode true, or the template already is): tags in a plain text are read by the parent as text.")] string? body = null,
        [Description("Whether the body is HTML. Send it with an HTML body; without it the template stays in the mode it is in.")] bool? isHtmlMode = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(user, CampEmailTemplateProposalKind.Code, "Camp", campId, Delta(("code", Text(templateCode)), ("subject", Text(subject)), ("body", Text(body)), ("isHtmlMode", Flag(isHtmlMode))), cancellationToken);

    // ----- the organizer -----

    [McpServerTool(Name = "propose_organizer_profile", Title = "Navrhnout profil organizace", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes a change of the profile of the organizer: the name, short name, web and contact. "
        + "This tool does not change the profile by itself: the proposal is saved in the app, where the organizer sees the difference and uses it or throws it away." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ProposeOrganizerProfile(
        ClaimsPrincipal user,
        [Description("The name of the organization, 2 to 120 characters.")] string? organizationName = null,
        [Description("The short name, at most 60 characters.")] string? shortName = null,
        [Description("The web (an address with https://).")] string? website = null,
        [Description("The contact e-mail.")] string? contactEmail = null,
        [Description("The contact telephone.")] string? contactPhone = null,
        [Description("Names of the optional values to empty: shortName, website, contactPhone. A value is either set or emptied, not both.")] string[]? clear = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, (caller, organizerId) =>
        {
            var delta = Delta(("organizationName", Text(organizationName)), ("shortName", Text(shortName)), ("website", Text(website)), ("contactEmail", Text(contactEmail)), ("contactPhone", Text(contactPhone)));
            return ApplyClear(delta, clear, ClearableProfileFields) is { } invalidClear
                ? Task.FromResult(invalidClear)
                : SaveAsync(caller, OrganizerProfileProposalKind.Code, "Organizer", organizerId, delta, cancellationToken);
        }, cancellationToken);

    [McpServerTool(Name = "propose_email_signature", Title = "Navrhnout podpis e-mailů", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes the signature of the e-mails of the organizer (HTML of the editor: p, ul/ol/li, strong, em, u, a, br, h3). This tool does not change the signature by itself: the proposal is saved in the app, where the organizer "
        + "sees a preview as the parent would read it and uses it or throws it away; until then every e-mail keeps the old signature." + AutoApplySentence + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ProposeEmailSignature(
        ClaimsPrincipal user,
        [Description("The signature as HTML.")] string? html = null,
        [Description("Whether the block about the event stands under the signature.")] bool? includeEventBlock = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, (caller, organizerId) =>
            SaveAsync(caller, OrganizerSignatureProposalKind.Code, "Organizer", organizerId, Delta(("html", Text(html)), ("includeEventBlock", Flag(includeEventBlock))), cancellationToken), cancellationToken);

    [McpServerTool(Name = "propose_invoice_numbering", Title = "Navrhnout číslování faktur", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes the numbering of invoices: of the organizer (without campId: the template and the next number) or of one event (with campId: its own series, template, next number and code of the event). "
        + "A number stands in the invoice, the e-mail and the PDF of every family, so this tool NEVER changes it: the proposal is saved in the app, where the organizer sees it and uses it or throws it away. Tell the organizer that it waits in the app." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ProposeInvoiceNumbering(
        ClaimsPrincipal user,
        [Description("Id of the event for the series of one event; leave it out for the numbering of the organizer.")] Guid? campId = null,
        [Description("The template of the number, for example {YYYY}{NNNN}.")] string? template = null,
        [Description("The next number of the series.")] int? nextNumber = null,
        [Description("An event only: whether the event has its own series.")] bool? ownSeriesEnabled = null,
        [Description("An event only: the code of the event in the number.")] string? eventCode = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, (caller, organizerId) => campId is { } id
            ? SaveAsync(caller, CampInvoiceNumberingProposalKind.Code, "Camp", id,
                Delta(("ownSeriesEnabled", Flag(ownSeriesEnabled)), ("template", Text(template)), ("nextNumber", Number(nextNumber)), ("eventCode", Text(eventCode))), cancellationToken)
            : SaveAsync(caller, OrganizerInvoiceNumberingProposalKind.Code, "Organizer", organizerId, Delta(("template", Text(template)), ("nextNumber", Number(nextNumber))), cancellationToken), cancellationToken);

    // ----- invoices -----

    [McpServerTool(Name = "propose_invoice_payment", Title = "Navrhnout platbu faktury", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes that a payment of an invoice be recorded: the amount received and, if it was not today, the day. The amount and the day stand in the invoice and in the confirmation the parent reads, so this tool NEVER "
        + "records anything: the proposal is saved in the app, where the organizer sees it and records the payment with one click or throws it away. Tell the organizer that it waits in the app." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public async Task<CallToolResult> ProposeInvoicePayment(
        ClaimsPrincipal user,
        [Description("Id of the invoice.")] Guid invoiceId,
        [Description("The amount received, greater than zero and at most what is still due, in the currency of the invoice.")] decimal amount,
        [Description("The day the payment was received, YYYY-MM-DD; leave it out for today.")] string? paidAt = null,
        CancellationToken cancellationToken = default)
    {
        var (day, refusal) = Day(paidAt, nameof(paidAt));
        return refusal ?? await ProposeAsync(user, InvoicePaymentProposalKind.Code, "Invoice", invoiceId, Delta(("amount", Number(amount)), ("paidAt", day)), cancellationToken);
    }

    [McpServerTool(Name = "propose_invoice_generation", Title = "Navrhnout vystavení faktur", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Proposes that the invoices of approved applications of an event be made with an issue date and a due date. The dates stand in the invoice, the e-mail and the PDF of every family, so this tool NEVER makes "
        + "an invoice: the proposal is saved in the app, where the organizer sees it and makes the invoices with one click or throws it away. At most Mcp:MaxBulkTargets applications (100 by default). Tell the organizer that it waits in the app." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public async Task<CallToolResult> ProposeInvoiceGeneration(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Ids of the applications.")] Guid[] applicationIds,
        [Description("The issue date, YYYY-MM-DD; leave it out for today.")] string? issueDate = null,
        [Description("The due date, YYYY-MM-DD; leave it out for the default of the application.")] string? dueDate = null,
        CancellationToken cancellationToken = default)
    {
        var (ids, refusal) = guard.Targets(applicationIds);
        if (refusal is not null)
        {
            return refusal;
        }

        var (issue, r1) = Day(issueDate, nameof(issueDate));
        var (due, r2) = Day(dueDate, nameof(dueDate));
        return r1 ?? r2 ?? await ProposeAsync(user, InvoiceGenerationProposalKind.Code, "Camp", campId, Delta(("applicationIds", Names(ids)), ("issueDate", issue), ("dueDate", due)), cancellationToken);
    }

    // ----- a bulk e-mail -----

    [McpServerTool(Name = "draft_bulk_email", Title = "Navrhnout hromadný e-mail", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ProposalSaved))]
    [McpSoftTextGuard]
    [Description("Writes a DRAFT of an e-mail to the parents of several applications of an event: a subject and a plain text. " + BulkVariablesSentence + " This tool NEVER sends anything: the draft is saved in the app, "
        + "where the organizer sees who it is for and how it reads for one of them, edits it and sends it himself (with his signature, the template of the event and the attachments he chooses), or throws it away; "
        + "no parent gets anything until then. At most Mcp:MaxBulkTargets applications (100 by default); siblings of one parent get one e-mail. Tell the organizer that it waits in the app." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> DraftBulkEmail(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Ids of the applications whose parents the e-mail is for; all of this event.")] Guid[] applicationIds,
        [Description("The subject, 1 to 200 characters; it may use the variables.")] string subject,
        [Description("The text, 1 to 5000 characters, plain text (no HTML, no signature: it is added when the organizer sends it); it may use the variables.")] string body,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, _) =>
        {
            var (ids, refusal) = guard.Targets(applicationIds);
            if (refusal is not null)
            {
                return refusal;
            }

            McpAudit.Target("Camp", campId);
            var (recipients, error, status) = await bulk.ListRecipientsAsync(campId, caller.UserId, caller.IsAdmin, ids, cancellationToken);
            if (recipients is null)
            {
                return McpToolResult.Lookup(error, status);
            }

            if (recipients.Items.Count != ids.Count)
            {
                return McpToolResult.Error($"Neplatný vstup: {ids.Count - recipients.Items.Count} z přihlášek není u této akce. Použijte jen přihlášky akce (list_camp_participants).");
            }

            if (recipients.ParentCount == 0)
            {
                return McpToolResult.Error("Neplatný vstup: u žádné z přihlášek není e-mail rodiče, e-mail by nikomu nedošel.");
            }

            return await SaveAsync(caller, BulkEmailProposalKind.Code, "Camp", campId,
                Delta(("applicationIds", Names(ids)), ("subject", Text(subject)), ("body", Text(body))), cancellationToken, DraftSentence);
        }, cancellationToken);

    private const string BulkVariablesSentence = "Each parent gets the text with the variables {{childName}}, {{guardianName}}, {{campName}}, {{campTerm}}, {{missingItems}} (the list of what the application "
        + "still lacks) and {{applicationUrl}} filled in from the application; a name in double braces that is none of these stays as it is.";
}
