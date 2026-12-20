using Microsoft.Extensions.Logging;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IApplicationChangeLogService"/>
public class ApplicationChangeLogService(
    IApplicationChangeRepository changes,
    IApplicationRepository applications,
    IOrganizerMailSettingsRepository mailSettings,
    IChildInfoRepository children,
    ICustomFieldRepository customFields,
    IEmailQueueService emailQueue,
    IEmailTemplateRenderer renderer,
    IUnitOfWork unitOfWork,
    TimeProvider time,
    ILogger<ApplicationChangeLogService> logger,
    TeamAccess? team = null) : IApplicationChangeLogService
{
    public async Task<ChangeBatch> RecordAsync(
        CampApplication application, Guid? actorUserId, ChangeActor actor, IEnumerable<FieldChange> fieldChanges, Guid? changeRequestId = null, CancellationToken cancellationToken = default)
    {
        // A draft has no history: nobody but the parent has seen it, and he is still writing it.
        if (application.SubmittedAt is null)
        {
            return ChangeBatch.Empty;
        }

        var real = fieldChanges.Where(c => c.IsChange).ToList();
        if (real.Count == 0)
        {
            return ChangeBatch.Empty;
        }

        var now = time.GetUtcNow().UtcDateTime;
        // The organizer is told about what a parent changed; what he or an approved correction changed is his own doing, so nobody is to be told (the rows never wait for a digest).
        var mode = actor == ChangeActor.Parent ? await ModeOfAsync(application, cancellationToken) : ChangeNotificationMode.Off;
        var rows = real.Select(change => new ApplicationChangeLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = application.Id,
            ChangedAt = now,
            ActorUserId = actorUserId,
            Actor = actor,
            FieldKey = Truncate(change.Key, ApplicationChangeLog.FieldKeyMaxLength)!,
            FieldLabel = Truncate(change.Label, ApplicationChangeLog.FieldLabelMaxLength)!,
            // A field that is not kept is dropped here: a value that never reaches the row cannot reach a log, an e-mail or a screen.
            OldValue = change.HideValues ? null : Truncate(FieldChange.Normalize(change.OldValue), ApplicationChangeLog.ValueMaxLength),
            NewValue = change.HideValues ? null : Truncate(FieldChange.Normalize(change.NewValue), ApplicationChangeLog.ValueMaxLength),
            ValuesHidden = change.HideValues,
            ChangeRequestId = changeRequestId,
            // "Off": nobody is to be told, so the row never waits for a digest.
            NotifiedAt = mode == ChangeNotificationMode.Off ? now : null,
        }).ToList();

        await changes.AddLogsAsync(rows, cancellationToken);
        return new ChangeBatch(rows, mode);
    }

    public async Task NotifyAsync(CampApplication application, ChangeBatch batch, CancellationToken cancellationToken = default)
    {
        if (!batch.HasChanges || batch.Mode != ChangeNotificationMode.Immediate)
        {
            return;
        }

        try
        {
            // The caller may have loaded the application with its event only (the parent's services do), so the organizer is fetched when it is not there.
            var organizer = application.Camp?.Organizer
                ?? (await applications.GetByIdWithCampAndOrganizerAsync(application.Id, cancellationToken))?.Camp?.Organizer;
            var email = organizer?.ContactEmail;
            if (string.IsNullOrWhiteSpace(email) || AnonymizedAccount.IsUndeliverable(email))
            {
                // Nobody to tell: the rows are left for the digest, which marks them done.
                return;
            }

            var ids = batch.Rows.Select(r => r.Id).ToList();
            var campName = application.Camp!.Name;
            var child = await children.GetByApplicationIdAsync(application.Id, cancellationToken);
            var body = ApplicationChangeMessages.ImmediateBody(
                campName, child is null ? null : $"{child.FirstName} {child.LastName}", batch.Rows.Select(r => r.FieldLabel),
                renderer.BuildOrganizerApplicationUrl(application.CampId, application.Id));
            // The claim and the e-mail stand or fall together: rows marked as told without a queued e-mail would never be told about again.
            await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                if (await changes.MarkNotifiedAsync(ids, time.GetUtcNow().UtcDateTime, ct) != ids.Count)
                {
                    throw new ChangesClaimedElsewhereException();
                }

                if (!await emailQueue.PublishEmailAsync(new EmailMessage
                {
                    TemplateCode = ApplicationChangeMessages.ImmediateTemplateCode,
                    NoticeToOrganizerId = organizer!.Id,
                    To = email.Trim(),
                    ToName = organizer.OrganizationName,
                    Subject = $"Změna přihlášky – {campName}",
                    Body = body,
                    CorrelationId = application.Id,
                }, ct))
                {
                    throw new EmailNotQueuedException();
                }

                return true;
            }, cancellationToken);
        }
        catch (ChangesClaimedElsewhereException)
        {
            // Another instance marked some of the rows and tells the organizer about them; this claim is rolled back.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Telling the organizer is a courtesy: the change is saved and in the history. Only the kind of failure is logged, never a value.
            logger.LogWarning("The organizer could not be told about a change of application {ApplicationId} ({ExceptionType})", application.Id, ex.GetType().Name);
        }
    }

    public async Task<(List<ApplicationChangeLogItemResponse>? Items, string? Error, int StatusCode)> ListAsync(
        Guid applicationId, Guid userId, bool isAdmin, bool hideSensitive = false, CancellationToken cancellationToken = default)
    {
        var application = await applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, team), "Přístup odepřen.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var rows = await changes.GetLogsByApplicationIdAsync(applicationId, cancellationToken);
        var hidden = hideSensitive ? await SensitiveRowsAsync(application.CampId, rows, cancellationToken) : [];
        return (rows.Select(r => Map(r, hidden.Contains(r.Id))).ToList(), null, 200);
    }

    /// <summary>
    /// The rows whose values an AI assistant and a key of the REST API do not get without the access to sensitive data (D-108, D-113), decided when the history is read and not when the row was written: the question that is sensitive today was perhaps not
    /// sensitive on the day the parent answered it, and a question that was deleted since cannot be judged, so its values are kept back too. The address of a representative is not given out
    /// by the tools of the guardians, so the history does not give it out either. The history in the application shows the values to the people it always did.
    /// </summary>
    private async Task<HashSet<Guid>> SensitiveRowsAsync(Guid campId, IReadOnlyCollection<ApplicationChangeLog> rows, CancellationToken cancellationToken)
    {
        var hidden = new HashSet<Guid>();
        var ofAnswers = rows.Where(r => r.FieldKey.StartsWith(CustomFieldKeyPrefix, StringComparison.Ordinal)).ToList();
        var harmless = ofAnswers.Count == 0
            ? new HashSet<string>()
            : (await customFields.GetByCampIdAsync(campId, cancellationToken)).Where(f => !f.IsSensitive).Select(f => f.Id.ToString()).ToHashSet();
        foreach (var row in rows)
        {
            if (row.FieldKey.StartsWith("guardian.", StringComparison.Ordinal) && row.FieldKey.EndsWith(".address", StringComparison.Ordinal))
            {
                hidden.Add(row.Id);
            }
            else if (row.FieldKey.StartsWith(CustomFieldKeyPrefix, StringComparison.Ordinal) && !harmless.Contains(row.FieldKey[CustomFieldKeyPrefix.Length..]))
            {
                // Not in the set of the questions known to be harmless: sensitive now, or gone.
                hidden.Add(row.Id);
            }
        }

        return hidden;
    }

    private const string CustomFieldKeyPrefix = "customField:";

    internal static ApplicationChangeLogItemResponse Map(ApplicationChangeLog row, bool hide = false)
    {
        var hideValues = hide || row.ValuesHidden;
        return new()
        {
            Id = row.Id,
            ChangedAt = row.ChangedAt,
            Actor = row.Actor,
            FieldLabel = row.FieldLabel,
            // Hidden again where it is given out: a row is never trusted to have dropped its values.
            OldValue = hideValues ? null : Shown(row.OldValue),
            NewValue = hideValues ? null : Shown(row.NewValue),
            ValuesHidden = hideValues,
        };
    }

    // A value that fills the whole column was cut and says so, which the mask of a birth number on its end relies on too.
    private static string? Shown(string? value) => value?.Length == ApplicationChangeLog.ValueMaxLength ? value + InboundPreview.Ellipsis : value;

    private async Task<ChangeNotificationMode> ModeOfAsync(CampApplication application, CancellationToken cancellationToken)
    {
        var organizerId = application.Camp?.OrganizerId;
        if (organizerId is not { } id)
        {
            return ChangeNotificationMode.Digest;
        }

        // The organizer who never saved mail settings has no row and gets the default, the digest.
        var settings = await mailSettings.GetReadOnlyByOrganizerIdAsync(id, cancellationToken);
        return settings?.ChangeNotification ?? ChangeNotificationMode.Digest;
    }

    private static string? Truncate(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}

/// <summary>The wording of the e-mails that tell an organizer about changes of sent applications (D-144): the child, the event and the names of the fields, never a value.</summary>
public static class ApplicationChangeMessages
{
    public const string ImmediateTemplateCode = "application_change_notice";

    public const string DigestTemplateCode = "application_change_digest";

    public static string ImmediateBody(string campName, string? childName, IEnumerable<string> labels, string applicationUrl)
    {
        // Plain text: TextToHtml escapes it once, whatever a parent typed into the name of the child or an organizer into the label of a question.
        var who = string.IsNullOrWhiteSpace(childName) ? "u přihlášky" : $"u přihlášky dítěte {childName.Trim()}";
        var list = string.Join(", ", labels.Distinct());
        return EmailHtml.TextToHtml($"V akci {campName} se {who} změnilo: {list}. Podrobnosti a historie změn jsou v přihlášce: {applicationUrl}");
    }

    /// <summary>One application of the digest: the event, the child (null when the application has no child yet), the labels of the changed fields and the link to the application.</summary>
    public sealed record DigestEntry(string CampName, string? ChildName, IReadOnlyList<string> Labels, string Url);

    /// <summary>The daily digest (D-144): per event the children whose application changed and the names of the changed fields; never a value. Plain text, escaped once by <c>TextToHtml</c>.</summary>
    public static string DigestBody(IReadOnlyList<DigestEntry> entries)
    {
        var text = new System.Text.StringBuilder("Od posledního souhrnu rodiče změnili tyto přihlášky:");
        foreach (var camp in entries.GroupBy(e => e.CampName))
        {
            text.Append("\n\n").Append(camp.Key).Append(':');
            foreach (var entry in camp)
            {
                var who = string.IsNullOrWhiteSpace(entry.ChildName) ? "přihláška bez dítěte" : entry.ChildName.Trim();
                text.Append("\n- ").Append(who).Append(": ").Append(string.Join(", ", entry.Labels)).Append(" (").Append(entry.Url).Append(')');
            }
        }

        return EmailHtml.TextToHtml(text.ToString());
    }
}

/// <summary>Thrown inside the transaction of a notification to roll the claim back when another instance has marked some of the rows: it tells the organizer about them. Not an error.</summary>
internal sealed class ChangesClaimedElsewhereException : Exception;

/// <summary>Thrown inside the transaction of a notification to roll the claim back when the e-mail was refused: the rows must stay unnotified, or the organizer never learns about them.</summary>
internal sealed class EmailNotQueuedException : Exception;
