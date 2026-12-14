using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

/// <summary>
/// The issue date of an uploaded document as a proposal states it (W1, D-138, D-142). <c>DocumentId</c> says which document of the application it is about (a selector, not a change). The date is
/// refused the way the service refuses it (in the future, older than the oldest date a person can have), so a proposal that could never be used is not even saved.
/// </summary>
public sealed class DocumentIssuedOnDraft : IValidatableObject
{
    public Guid? DocumentId { get; set; }

    public DateTime? IssuedOn { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (IssuedOn is { } day && DocumentValidityRules.IssueDateError(day, PragueTime.ToPragueDate(DateTime.UtcNow)) is { } error)
        {
            yield return new ValidationResult(error, [nameof(IssuedOn)]);
        }
    }
}

/// <summary>
/// The issue date of a document of an application, as the assistant proposes it (W1, D-138, D-142). The date decides whether the document is valid for the event, and with it what the parent is told ("platnost
/// končí před koncem akce", an item of the readiness, the e-mail of the urge), so an assistant does not write it: it proposes, and <see cref="IApplicationDocumentService.SetIssuedOnAsync"/> sets it when the
/// organizer clicks "Použít". The proposal is about an application (the target) and a document of it (the selector); the present state a proposal is compared with is the date the document has now, so a date set
/// since the proposal asks for a new confirmation.
/// </summary>
public sealed class DocumentIssuedOnProposalKind(IApplicationDocumentService documents) : McpProposalKind<DocumentIssuedOnDraft>
{
    public const string Code = "document_issued_on";

    public override string Kind => Code;

    public override string Title => "Datum vystavení dokumentu";

    /// <summary>A date that decides the validity of a document the assistant never saw (D-121): a person always decides, even with the automatic use of proposals on.</summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Application";

    public override IReadOnlyList<McpProposalField> Fields { get; } = [new("documentId", "Dokument", IsSelector: true), new("issuedOn", "Datum vystavení")];

    protected override async Task<(DocumentIssuedOnDraft? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        if (targetId is not { } applicationId)
        {
            return (null, null, "Chybí přihláška.", 400);
        }

        if (!Guid.TryParse(delta["documentId"]?.GetValue<string>(), out var documentId))
        {
            return (null, null, "Chybí dokument (documentId).", 400);
        }

        // The list of the documents is the organizer's read of the application: an application of another organizer is refused there, and said to be missing here, as every other target.
        var (list, error, status) = await documents.GetDocumentsAsync(applicationId, caller.UserId, "Organizer", caller.IsAdmin, cancellationToken);
        if (list is null)
        {
            return (null, null, status == 403 ? "Přihláška nenalezena." : error, status == 403 ? 404 : status);
        }

        var document = list.FirstOrDefault(d => d.Id == documentId);
        return document is null
            ? (null, null, "Dokument nenalezen.", 404)
            : (new DocumentIssuedOnDraft { DocumentId = document.Id, IssuedOn = document.IssuedOn }, document.RequiredDocumentName, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, DocumentIssuedOnDraft request, Caller caller, CancellationToken cancellationToken)
    {
        var (response, error, status) = await documents.SetIssuedOnAsync(targetId!.Value, request.DocumentId!.Value, caller.UserId, request.IssuedOn, caller.IsAdmin, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    // The detail of an application is addressed with its event, which a kind does not know: the list of applications is where the organizer finds it.
    public override string? LinkOf(Guid? targetId, Guid? createdId) => "/organizer/applications";
}
