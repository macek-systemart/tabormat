using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

/// <summary>
/// A custom question of an event as a proposal states it: flat values, so that the organizer reads them one by one. <c>FieldId</c> says which question an update is about (a selector, not a
/// change); the options are their labels in the order the parent sees them. The draft is turned into the request of the REST call only when the organizer clicks.
/// </summary>
public sealed class CustomFieldDraft
{
    public Guid? FieldId { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CustomFieldType? FieldType { get; set; }

    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Label { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    public bool IsRequired { get; set; }

    public bool IsSensitive { get; set; }

    public int SortOrder { get; set; }

    public int? ValidationMinLength { get; set; }

    public int? ValidationMaxLength { get; set; }

    [StringLength(500)]
    public string? ValidationRegex { get; set; }

    public decimal? ValidationMinValue { get; set; }

    public decimal? ValidationMaxValue { get; set; }

    public DateTime? ValidationMinDate { get; set; }

    public DateTime? ValidationMaxDate { get; set; }

    public int? ValidationMaxSelectCount { get; set; }

    public string[]? ValidationAllowedFileTypes { get; set; }

    public int? ValidationMaxFileSizeMB { get; set; }

    [MaxLength(100)]
    public string[]? Options { get; set; }
}

internal static class CustomFieldProposalFields
{
    public static readonly McpProposalField FieldId = new("fieldId", "Otázka", IsSelector: true);

    /// <summary>What an update of a question may set: the label and the help text, the options, the limits and the position, the things D-120 and D-121 took from the tool that changes a question.</summary>
    public static readonly IReadOnlyList<McpProposalField> Update =
    [
        FieldId,
        new("label", "Text otázky", IsText: true),
        new("description", "Nápověda k otázce", IsText: true),
        new("options", "Možnosti výběru", IsText: true),
        new("sortOrder", "Pořadí otázky"),
        new("validationMinLength", "Nejmenší délka odpovědi"),
        new("validationMaxLength", "Největší délka odpovědi"),
        new("validationRegex", "Vzor odpovědi"),
        new("validationMinValue", "Nejmenší číslo"),
        new("validationMaxValue", "Největší číslo"),
        new("validationMinDate", "Nejdřívější datum"),
        new("validationMaxDate", "Nejpozdější datum"),
        new("validationMaxSelectCount", "Nejvíce vybraných možností"),
        new("validationAllowedFileTypes", "Povolené typy souborů"),
        new("validationMaxFileSizeMB", "Největší soubor (MB)"),
    ];

    /// <summary>A new question: everything an update sets, and the type, the obligation to answer and the sensitivity.</summary>
    public static readonly IReadOnlyList<McpProposalField> Create =
    [
        new("fieldType", "Typ otázky"),
        new("isRequired", "Povinná odpověď"),
        new("isSensitive", "Citlivá odpověď (skrytá před AI asistenty)"),
        .. Update.Where(f => !f.IsSelector),
    ];
}

/// <summary>
/// The requests of the REST calls a draft of a question becomes: the same at the click and when the proposal is made, where the request is validated as the REST call
/// validates it (an option is 1 to 200 characters, a new question has a type).
/// </summary>
internal static class CustomFieldRequests
{
    public const string MissingTypeText = "Neplatný vstup: typ otázky (fieldType) chybí.";

    public static CreateCustomFieldRequest Create(CustomFieldDraft draft) => new()
    {
        FieldType = draft.FieldType,
        Label = draft.Label,
        Description = draft.Description,
        IsRequired = draft.IsRequired,
        IsSensitive = draft.IsSensitive,
        SortOrder = draft.SortOrder,
        ValidationMinLength = draft.ValidationMinLength,
        ValidationMaxLength = draft.ValidationMaxLength,
        ValidationRegex = draft.ValidationRegex,
        ValidationMinValue = draft.ValidationMinValue,
        ValidationMaxValue = draft.ValidationMaxValue,
        ValidationMinDate = draft.ValidationMinDate,
        ValidationMaxDate = draft.ValidationMaxDate,
        ValidationMaxSelectCount = draft.ValidationMaxSelectCount,
        ValidationAllowedFileTypes = draft.ValidationAllowedFileTypes,
        ValidationMaxFileSizeMB = draft.ValidationMaxFileSizeMB,
        Options = draft.Options?.Select((label, i) => new CustomFieldOptionDto { Value = label, Label = label, SortOrder = i }).ToList(),
    };

    /// <summary>
    /// The update of a question: an option keeps the value of the option of the same label in <paramref name="values"/> (the answers parents gave stay attached to it), a new label
    /// is a new option. <paramref name="isSensitive"/> is the saved flag (a proposal never changes it).
    /// </summary>
    public static UpdateCustomFieldRequest Update(CustomFieldDraft draft, bool? isSensitive, IReadOnlyDictionary<string, string> values) => new()
    {
        Label = draft.Label,
        Description = draft.Description,
        IsRequired = draft.IsRequired,
        IsSensitive = isSensitive,
        SortOrder = draft.SortOrder,
        ValidationMinLength = draft.ValidationMinLength,
        ValidationMaxLength = draft.ValidationMaxLength,
        ValidationRegex = draft.ValidationRegex,
        ValidationMinValue = draft.ValidationMinValue,
        ValidationMaxValue = draft.ValidationMaxValue,
        ValidationMinDate = draft.ValidationMinDate,
        ValidationMaxDate = draft.ValidationMaxDate,
        ValidationMaxSelectCount = draft.ValidationMaxSelectCount,
        ValidationAllowedFileTypes = draft.ValidationAllowedFileTypes,
        ValidationMaxFileSizeMB = draft.ValidationMaxFileSizeMB,
        Options = draft.Options?.Select((label, i) => new CustomFieldOptionDto { Value = values.GetValueOrDefault(label, label), Label = label, SortOrder = i }).ToList(),
    };
}

/// <summary>A change of a custom question of an event the assistant proposes (D-123): the text, the help, the options, the limits and the position of the question, made by <see cref="ICustomFieldService.UpdateAsync"/>.</summary>
public sealed class CustomFieldUpdateProposalKind(ICustomFieldService customFields, McpProposalOwnership ownership) : McpProposalKind<CustomFieldDraft>
{
    public const string Code = "custom_field_update";

    public override string Kind => Code;

    public override string Title => "Změna vlastní otázky";

    /// <summary>
    /// What the application asks parents changes only by a person, even with the automatic use of proposals on: the AI could otherwise turn an ordinary question into
    /// one about health and read the answers (it gets the answers of a question that is not marked sensitive).
    /// </summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Camp";

    public override IReadOnlyList<McpProposalField> Fields => CustomFieldProposalFields.Update;

    protected override async Task<(CustomFieldDraft? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        if (camp is null)
        {
            return (null, null, error, status);
        }

        if (!Guid.TryParse(delta["fieldId"]?.GetValue<string>(), out var fieldId))
        {
            return (null, null, "Chybí otázka (fieldId).", 400);
        }

        var (field, fieldError, fieldStatus) = await customFields.GetByIdAsync(camp.Id, fieldId, caller.UserId, caller.IsAdmin, cancellationToken);
        if (field is null)
        {
            return (null, null, fieldError, fieldStatus);
        }

        return (new CustomFieldDraft
        {
            FieldId = field.Id,
            Label = field.Label,
            Description = field.Description,
            IsRequired = field.IsRequired,
            IsSensitive = field.IsSensitive,
            SortOrder = field.SortOrder,
            ValidationMinLength = field.ValidationMinLength,
            ValidationMaxLength = field.ValidationMaxLength,
            ValidationRegex = field.ValidationRegex,
            ValidationMinValue = field.ValidationMinValue,
            ValidationMaxValue = field.ValidationMaxValue,
            ValidationMinDate = field.ValidationMinDate,
            ValidationMaxDate = field.ValidationMaxDate,
            ValidationMaxSelectCount = field.ValidationMaxSelectCount,
            ValidationAllowedFileTypes = field.ValidationAllowedFileTypes,
            ValidationMaxFileSizeMB = field.ValidationMaxFileSizeMB,
            Options = field.Options?.Where(o => o.IsActive).OrderBy(o => o.SortOrder).Select(o => o.Label).ToArray(),
        }, $"{camp.Name}: {field.Label}", null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, CustomFieldDraft request, Caller caller, CancellationToken cancellationToken)
    {
        var fieldId = request.FieldId!.Value;
        var (current, readError, readStatus) = await customFields.GetByIdAsync(targetId!.Value, fieldId, caller.UserId, caller.IsAdmin, cancellationToken);
        if (current is null)
        {
            return (null, readError, readStatus);
        }

        // An option that keeps its label keeps its value, so the answers parents already gave stay attached to it; a new label is a new option.
        var values = current.Options?.Where(o => o.IsActive).GroupBy(o => o.Label).ToDictionary(g => g.Key, g => g.First().Value) ?? [];
        var update = CustomFieldRequests.Update(request, current.IsSensitive, values);

        var (response, error, status) = await customFields.UpdateAsync(targetId.Value, fieldId, caller.UserId, caller.IsAdmin, update, cancellationToken: cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    // The values of the options the question has today are not known here; an option keeps its label as the value, which is what the REST call validates.
    protected override (object? Request, string? Error) RestRequestOf(CustomFieldDraft draft) =>
        (CustomFieldRequests.Update(draft, isSensitive: null, new Dictionary<string, string>()), null);

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=custom-fields" : null;
}

/// <summary>A new custom question of an event the assistant proposes (D-123), made by <see cref="ICustomFieldService.CreateAsync"/> when the organizer clicks.</summary>
public sealed class CustomFieldCreateProposalKind(ICustomFieldService customFields, McpProposalOwnership ownership) : McpProposalKind<CustomFieldDraft>
{
    public const string Code = "custom_field_create";

    public override string Kind => Code;

    public override string Title => "Nová vlastní otázka";

    /// <summary>
    /// What the application asks parents changes only by a person, even with the automatic use of proposals on: the AI could otherwise turn an ordinary question into
    /// one about health and read the answers (it gets the answers of a question that is not marked sensitive).
    /// </summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Camp";

    public override bool Creates => true;

    public override IReadOnlyList<McpProposalField> Fields => CustomFieldProposalFields.Create;

    protected override async Task<(CustomFieldDraft? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        return camp is null ? (null, null, error, status) : (new CustomFieldDraft(), camp.Name, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, CustomFieldDraft request, Caller caller, CancellationToken cancellationToken)
    {
        if (request.FieldType is null)
        {
            return (null, CustomFieldRequests.MissingTypeText, 400);
        }

        var (response, error, status) = await customFields.CreateAsync(targetId!.Value, caller.UserId, caller.IsAdmin, CustomFieldRequests.Create(request), cancellationToken);
        return response is null ? (null, error, status) : (response.Id, null, 200);
    }

    protected override (object? Request, string? Error) RestRequestOf(CustomFieldDraft draft) =>
        draft.FieldType is null ? (null, CustomFieldRequests.MissingTypeText) : (CustomFieldRequests.Create(draft), null);

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=custom-fields" : null;
}

/// <summary>A required document as a proposal states it; <c>DocumentId</c> says which one an update is about (a selector, not a change).</summary>
public sealed class RequiredDocumentDraft
{
    public Guid? DocumentId { get; set; }

    [Required]
    [StringLength(100, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DocumentType DocumentType { get; set; } = DocumentType.Jine;

    public bool SubmissionRequired { get; set; } = true;

    public string[]? AllowedFileTypes { get; set; }

    /// <summary>How many months the document is valid from its issue date; null for a type without a validity (W1, D-138). The proposal states it, the organizer's click makes it.</summary>
    [Range(1, 120)]
    public int? ValidityMonths { get; set; }

    public bool RequiresIssueDate { get; set; }

    public bool RequiresOriginal { get; set; }
}

internal static class RequiredDocumentProposalFields
{
    public static readonly McpProposalField DocumentId = new("documentId", "Dokument", IsSelector: true);

    // What the validity and the original say stands in what the parent is told ("platnost končí před koncem akce", the date he enters) and in the entry check (W1, D-138, D-141), so the assistant proposes it.
    private static readonly McpProposalField[] Validity =
    [
        new("validityMonths", "Platnost v měsících od vystavení"),
        new("requiresIssueDate", "Rodič zadává datum vystavení"),
        new("requiresOriginal", "Originál se kontroluje při nástupu"),
    ];

    public static readonly IReadOnlyList<McpProposalField> Update = [DocumentId, new("name", "Název dokumentu", IsText: true), new("description", "Popis dokumentu", IsText: true), .. Validity];

    public static readonly IReadOnlyList<McpProposalField> Create =
    [
        new("name", "Název dokumentu", IsText: true),
        new("description", "Popis dokumentu", IsText: true),
        new("documentType", "Druh dokumentu"),
        new("submissionRequired", "Rodič ho musí nahrát"),
        new("allowedFileTypes", "Povolené typy souborů"),
        .. Validity,
    ];
}

/// <summary>A change of the name or the description of a required document the assistant proposes (D-123), made by <see cref="ICampRequiredDocumentService.UpdateAsync"/>.</summary>
public sealed class RequiredDocumentUpdateProposalKind(ICampRequiredDocumentService documents, McpProposalOwnership ownership) : McpProposalKind<RequiredDocumentDraft>
{
    public const string Code = "required_document_update";

    public override string Kind => Code;

    public override string Title => "Změna požadovaného dokumentu";

    /// <summary>
    /// What the application asks parents changes only by a person, even with the automatic use of proposals on: the AI could otherwise ask parents for a
    /// document the organizer never wanted (a medical report instead of a consent).
    /// </summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Camp";

    public override IReadOnlyList<McpProposalField> Fields => RequiredDocumentProposalFields.Update;

    protected override async Task<(RequiredDocumentDraft? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        if (camp is null)
        {
            return (null, null, error, status);
        }

        if (!Guid.TryParse(delta["documentId"]?.GetValue<string>(), out var documentId))
        {
            return (null, null, "Chybí dokument (documentId).", 400);
        }

        var (list, listError, listStatus) = await documents.GetByCampIdAsync(camp.Id, caller.UserId, caller.IsAdmin, cancellationToken);
        if (list is null)
        {
            return (null, null, listError, listStatus);
        }

        var document = list.FirstOrDefault(d => d.Id == documentId);
        return document is null
            ? (null, null, "Dokument nenalezen.", 404)
            : (new RequiredDocumentDraft
            {
                DocumentId = document.Id,
                Name = document.Name,
                Description = document.Description,
                DocumentType = document.DocumentType,
                SubmissionRequired = document.SubmissionRequired,
                AllowedFileTypes = document.AllowedFileTypes,
                ValidityMonths = document.ValidityMonths,
                RequiresIssueDate = document.RequiresIssueDate,
                RequiresOriginal = document.RequiresOriginal,
            }, $"{camp.Name}: {document.Name}", null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, RequiredDocumentDraft request, Caller caller, CancellationToken cancellationToken)
    {
        var update = new UpdateRequiredDocumentRequest
        {
            Name = request.Name,
            Description = request.Description,
            DocumentType = request.DocumentType,
            SubmissionRequired = request.SubmissionRequired,
            AllowedFileTypes = request.AllowedFileTypes,
            ValidityMonths = request.ValidityMonths,
            RequiresIssueDate = request.RequiresIssueDate,
            RequiresOriginal = request.RequiresOriginal,
        };

        var (response, error, status) = await documents.UpdateAsync(targetId!.Value, request.DocumentId!.Value, caller.UserId, caller.IsAdmin, update, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=documents" : null;
}

/// <summary>A new required document of an event the assistant proposes (D-123), made by <see cref="ICampRequiredDocumentService.CreateAsync"/> when the organizer clicks.</summary>
public sealed class RequiredDocumentCreateProposalKind(ICampRequiredDocumentService documents, McpProposalOwnership ownership) : McpProposalKind<RequiredDocumentDraft>
{
    public const string Code = "required_document_create";

    public override string Kind => Code;

    public override string Title => "Nový požadovaný dokument";

    /// <summary>
    /// What the application asks parents changes only by a person, even with the automatic use of proposals on: the AI could otherwise ask parents for a
    /// document the organizer never wanted (a medical report instead of a consent).
    /// </summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Camp";

    public override bool Creates => true;

    public override IReadOnlyList<McpProposalField> Fields => RequiredDocumentProposalFields.Create;

    protected override async Task<(RequiredDocumentDraft? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        return camp is null ? (null, null, error, status) : (new RequiredDocumentDraft(), camp.Name, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, RequiredDocumentDraft request, Caller caller, CancellationToken cancellationToken)
    {
        var create = new CreateRequiredDocumentRequest
        {
            Name = request.Name,
            Description = request.Description,
            DocumentType = request.DocumentType,
            SubmissionRequired = request.SubmissionRequired,
            AllowedFileTypes = request.AllowedFileTypes,
            ValidityMonths = request.ValidityMonths,
            RequiresIssueDate = request.RequiresIssueDate,
            RequiresOriginal = request.RequiresOriginal,
        };

        var (response, error, status) = await documents.CreateAsync(targetId!.Value, caller.UserId, caller.IsAdmin, create, cancellationToken);
        return response is null ? (null, error, status) : (response.Id, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=documents" : null;
}
