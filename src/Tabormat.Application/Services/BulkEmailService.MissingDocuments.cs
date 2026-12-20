using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>
/// The urge of a missing document (W1, D-142): the e-mail <c>document_missing_reminder</c> to the parents of the applications that have no document of a type, only a rejected one or one that
/// is valid for too short a time. It is the mechanism of the bulk e-mail (W7): the same outbox, the same history, the same identity of the organizer, the same list of what is missing for each
/// parent; only the text is the template of the event and the recipients are chosen by the server, never by the caller.
/// </summary>
public partial class BulkEmailService
{
    public const string MissingDocumentsTemplateCode = "document_missing_reminder";

    /// <summary>What the urge decided: the applications that lack the document (with the sentences the parent is told), the ones it reaches grouped by address and the ones it cannot reach.</summary>
    private sealed record MissingDocumentsPlan(
        Camp Camp,
        string? DocumentName,
        List<MissingDocumentsReminderDocumentResponse> Documents,
        List<CampApplication> Urged,
        List<CampApplication> WithoutEmail,
        List<List<CampApplication>> Groups,
        ReplyContext Context);

    // A gap of the parent: the document is missing, rejected or invalid. What waits for the organizer (a review, a date, an original) is not asked of the parent.
    private static bool IsDocumentGap(ReadinessItemResponse item) =>
        item.Severity == ReadinessSeverity.Missing
        && item.RequiredDocumentId is not null
        && item.Kind is ReadinessItemKind.DocumentMissing or ReadinessItemKind.DocumentRejected or ReadinessItemKind.DocumentInvalid;

    private async Task<(MissingDocumentsPlan? Plan, string? Error, int StatusCode)> PlanMissingDocumentsAsync(
        Guid campId, Guid userId, bool isAdmin, AccessIntent intent, Guid? requiredDocumentId, IReadOnlyCollection<Guid>? onlyApplicationIds, CancellationToken cancellationToken)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), intent);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var required = await _requiredDocumentRepository.GetByCampIdAsync(campId, cancellationToken);
        var chosenDocument = requiredDocumentId is { } id ? required.FirstOrDefault(d => d.Id == id) : null;
        if (requiredDocumentId is not null && chosenDocument is null)
        {
            return (null, "Dokument nenalezen.", 404);
        }

        // Like the readiness and the default of the bulk e-mail: the submitted applications that are alive (new, waiting for a completion, approved).
        var applications = (await _applicationRepository.GetAllByCampIdAsync(campId, null, null, null, "createdAt", cancellationToken))
            .Where(ApplicationReadinessCalculator.Applies)
            .ToList();
        var items = await _readiness.GetItemsAsync(camp, applications, ReadinessAudience.Parent, cancellationToken);
        var gaps = applications.ToDictionary(
            a => a.Id,
            a => items.TryGetValue(a.Id, out var list) ? list.Where(IsDocumentGap).ToList() : []);

        var documents = required
            .Select(d => new MissingDocumentsReminderDocumentResponse
            {
                RequiredDocumentId = d.Id,
                Name = d.Name,
                ApplicationCount = gaps.Values.Count(g => g.Any(i => i.RequiredDocumentId == d.Id)),
            })
            .ToList();

        bool Asked(ReadinessItemResponse item) => requiredDocumentId is null || item.RequiredDocumentId == requiredDocumentId;
        var urged = applications.Where(a => gaps[a.Id].Any(Asked) && (onlyApplicationIds is null || onlyApplicationIds.Contains(a.Id))).ToList();
        var asked = urged.ToDictionary(a => a.Id, a => (IReadOnlyList<ReadinessItemResponse>)gaps[a.Id].Where(Asked).ToList());
        var reachable = urged.Where(a => !string.IsNullOrWhiteSpace(a.Parent?.Email)).ToList();
        var groups = reachable
            .GroupBy(a => a.Parent!.Email.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.ToList())
            .ToList();

        // The names and the guardians as for the bulk e-mail, but the list of what is missing is only what the urge is about.
        var context = (await LoadContextAsync(camp, urged, false, cancellationToken)) with { Items = asked };
        return (new MissingDocumentsPlan(camp, chosenDocument?.Name, documents, urged, [.. urged.Except(reachable)], groups, context), null, 200);
    }

    /// <summary>The message one parent address gets: the template of the event with the names and the list of that parent's own gaps; the plain text of the same content when the template cannot be rendered.</summary>
    private async Task<(string Subject, string Body)> RenderMissingDocumentsAsync(
        Camp camp, List<CampApplication> applications, ReplyContext context, CancellationToken cancellationToken)
    {
        var values = ValuesOf(camp, applications, context);
        var missingItems = EmailHtml.TextToHtml(values[ReplyVariables.MissingItems]);
        var variables = new Dictionary<string, string>
        {
            ["childName"] = values[ReplyVariables.ChildName],
            ["guardianName"] = values[ReplyVariables.GuardianName],
            ["campName"] = camp.Name,
            ["campTerm"] = values[ReplyVariables.CampTerm],
            ["missingItems"] = missingItems,
            ["organizerName"] = camp.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = camp.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = camp.Organizer?.ContactPhone ?? string.Empty,
            ["parentApplicationUrl"] = values[ReplyVariables.ApplicationUrl],
        };

        var (rendered, _, renderCode) = await _emailTemplateRenderer.RenderAsync(MissingDocumentsTemplateCode, camp.Id, variables, cancellationToken);
        if (renderCode == 200 && rendered is not null)
        {
            return (rendered.Subject, rendered.Body);
        }

        var fallback = $"<p>Dobrý den,</p><p>k přihlášce nám ještě chybí dokumenty (akce: {EmailHtml.Encode(camp.Name)}):</p><p>{missingItems}</p>"
            + $"<p>Nahrajte je prosím v přihlášce: {EmailHtml.Encode(values[ReplyVariables.ApplicationUrl])}</p>";
        return ($"Chybí dokumenty k přihlášce – {camp.Name}", await _emailTemplateRenderer.AppendSignatureAsync(fallback, camp.Id, cancellationToken));
    }

    public async Task<(MissingDocumentsReminderPreviewResponse? Response, string? Error, int StatusCode)> PreviewMissingDocumentsReminderAsync(
        Guid campId, Guid userId, bool isAdmin, Guid? requiredDocumentId, CancellationToken cancellationToken = default)
    {
        var (plan, error, statusCode) = await PlanMissingDocumentsAsync(campId, userId, isAdmin, AccessIntent.Read, requiredDocumentId, null, cancellationToken);
        if (plan is null)
        {
            return (null, error, statusCode);
        }

        var response = new MissingDocumentsReminderPreviewResponse
        {
            RequiredDocumentId = requiredDocumentId,
            Documents = plan.Documents,
            Recipients = [.. plan.Urged
                .Select(a => new MissingDocumentsReminderRecipientResponse
                {
                    ApplicationId = a.Id,
                    ChildName = RecipientOf(a, plan.Context).ChildName,
                    HasParentEmail = !string.IsNullOrWhiteSpace(a.Parent?.Email),
                    Items = [.. plan.Context.Items[a.Id].Select(i => i.Label)],
                })
                .OrderBy(r => r.ChildName, StringComparer.CurrentCultureIgnoreCase)],
            ApplicationCount = plan.Groups.Sum(g => g.Count),
            ParentCount = plan.Groups.Count,
            WithoutEmailCount = plan.WithoutEmail.Count,
        };

        if (plan.Groups.Count > 0)
        {
            (response.Subject, response.Body) = await RenderMissingDocumentsAsync(plan.Camp, plan.Groups[0], plan.Context, cancellationToken);
        }

        return (response, null, 200);
    }

    // D-023: the e-mails it queues in the outbox and the entries of the history are committed in one transaction.
    public Task<(BulkEmailResponse? Response, string? Error, int StatusCode)> SendMissingDocumentsReminderAsync(
        Guid campId, Guid userId, bool isAdmin, Guid? requiredDocumentId, IReadOnlyCollection<Guid>? onlyApplicationIds = null, CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => SendMissingDocumentsReminderCoreAsync(campId, userId, isAdmin, requiredDocumentId, onlyApplicationIds, ct), cancellationToken);

    private async Task<(BulkEmailResponse? Response, string? Error, int StatusCode)> SendMissingDocumentsReminderCoreAsync(
        Guid campId, Guid userId, bool isAdmin, Guid? requiredDocumentId, IReadOnlyCollection<Guid>? onlyApplicationIds, CancellationToken cancellationToken)
    {
        var (plan, error, statusCode) = await PlanMissingDocumentsAsync(campId, userId, isAdmin, AccessIntent.Write, requiredDocumentId, onlyApplicationIds, cancellationToken);
        if (plan is null)
        {
            return (null, error, statusCode);
        }

        if (plan.Groups.Count == 0)
        {
            return (null, plan.WithoutEmail.Count > 0
                ? "Rodiče těchto přihlášek nemají e-mail, nikomu není co poslat."
                : "Žádné přihlášce nechybí dokument, který by šlo urgovat.", 400);
        }

        // Everything is rendered before anything is queued: a message that cannot be made stops the whole send.
        var messages = new List<ParentMessage>();
        foreach (var group in plan.Groups)
        {
            var (subject, body) = await RenderMissingDocumentsAsync(plan.Camp, group, plan.Context, cancellationToken);
            messages.Add(new ParentMessage(group[0].Parent!.Email.Trim(), group, subject, body));
        }

        var queued = await QueueMessagesAsync(plan.Camp, userId, MissingDocumentsTemplateCode, messages, null, cancellationToken);
        var what = plan.DocumentName is null ? "všechny chybějící dokumenty" : $"dokument „{plan.DocumentName}“";
        var logId = await LogSendAsync(
            campId, userId, "Urgence chybějících dokumentů", $"Urgence: {what}. Přihlášek: {plan.Groups.Sum(g => g.Count)}.", queued, cancellationToken);

        return (new BulkEmailResponse { RecipientCount = queued, EmailSendLogId = logId }, null, 202);
    }
}
